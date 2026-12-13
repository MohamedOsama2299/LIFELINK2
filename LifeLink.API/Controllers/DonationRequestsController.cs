using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using LifeLink.BLL.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace LifeLink.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class DonationRequestsController(
    IUnitOfWork unitOfWork,
    ILocationService locationService,
    IDonationRequestService donationRequestService,
    IHubContext<NotificationHub> hubContext,
    IHubContext<LocationHub> locationHubContext) : ControllerBase
{
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();
    private IGenericRepository<Notification> NotificationRepo => unitOfWork.Repository<Notification>();

    /// <summary>
    /// Creates a new blood donation request for the authenticated user. HospitalId is optional.
    /// Set <c>IsExchange = true</c> for a direct hospital blood-bank exchange (excluded from public lists).
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<DonationRequestResponseDto>> Create(
        [FromBody] CreateDonationRequestDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        // Extract authenticated UserId from JWT claims
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        // Verify the requesting user exists in the database
        var userExists = await UserRepo.ExistsAsync(currentUserId.Value, ct);
        if (!userExists)
        {
            return Unauthorized(new { message = $"User with ID {currentUserId.Value} does not exist." });
        }

        // Handle optional HospitalId: values <= 0 (e.g. Swagger default 0) are treated as null
        int? targetHospitalId = dto.HospitalId > 0 ? dto.HospitalId : null;

        // If a specific hospital ID is provided, verify it exists to prevent FK violation
        if (targetHospitalId.HasValue)
        {
            var hospitalExists = await HospitalRepo.ExistsAsync(targetHospitalId.Value, ct);
            if (!hospitalExists)
            {
                return BadRequest(new { message = $"Hospital with ID {targetHospitalId.Value} does not exist." });
            }
        }

        if (!UrgencyLevels.TryNormalize(dto.UrgencyLevel, out var normalizedUrgency))
        {
            return BadRequest(new
            {
                message = $"Invalid urgency level '{dto.UrgencyLevel}'. Accepted values are: {string.Join(", ", UrgencyLevels.AcceptedInputs)}."
            });
        }

        var request = new DonationRequest
        {
            UserId    = currentUserId.Value,
            PatientName = dto.PatientName,
            BloodType   = dto.BloodTypeRequired,
            HospitalId  = targetHospitalId,
            UrgencyLevel = normalizedUrgency,
            UnitsNeeded = dto.UnitsNeeded,
            Notes       = dto.Notes,
            Latitude    = dto.Latitude,
            Longitude   = dto.Longitude,
            IsExchange  = dto.IsExchange,   // ← new field
            IsFulfilled = false,
            IsCancelled = false,            // ← new field
            Status      = "Pending",
            ExpiresAt   = dto.ExpiresAt
        };

        await RequestRepo.AddAsync(request, ct);

        // ── Fan-out notifications to nearby matching donors (public requests only) ───
        // Exchange requests are private arrangements — no broadcast.
        if (!request.IsExchange)
        {
            await BroadcastNewRequestNotificationsAsync(request, currentUserId.Value, ct);
        }

        await unitOfWork.CompleteAsync(ct);

        var response = MapToResponseDto(request);
        return CreatedAtAction(nameof(GetById), new { id = request.Id }, response);
    }

    /// <summary>
    /// Retrieves all active (unfulfilled, non-cancelled) public donation requests.
    /// Exchange requests (<see cref="DonationRequest.IsExchange"/> == true) are intentionally excluded
    /// because they are private, hospital-coordinated arrangements.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<DonationRequestResponseDto>>> GetAllActive(CancellationToken ct)
    {
        var requests = await RequestRepo.FindAsync(
            dr => !dr.IsFulfilled && !dr.IsCancelled && !dr.IsExchange,
            ct);

        return Ok(requests.Select(MapToResponseDto));
    }

    /// <summary>
    /// Retrieves all donation requests belonging to the authenticated user, newest first,
    /// including fulfilled, cancelled, and expired requests.
    /// </summary>
    [HttpGet("mine")]
    public async Task<ActionResult<IEnumerable<DonationRequestResponseDto>>> GetMine(CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var requests = await RequestRepo.FindAsync(dr => dr.UserId == currentUserId.Value, ct);
        return Ok(requests
            .OrderByDescending(dr => dr.CreatedAt)
            .Select(MapToResponseDto));
    }

    /// <summary>
    /// Retrieves a donation request by its ID.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<DonationRequestResponseDto>> GetById(int id, CancellationToken ct)
    {
        var request = await RequestRepo.GetByIdAsync(id, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        if (request.IsExchange && !User.IsAdmin() && !User.IsHospitalStaff() && request.UserId != User.GetUserId())
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        return Ok(MapToResponseDto(request));
    }

    /// <summary>
    /// Marks an open donation request as fulfilled.
    /// Only the original creator or an Admin may mark a request as fulfilled.
    /// </summary>
    [HttpPut("{id:int}/fulfill")]
    public async Task<IActionResult> MarkAsFulfilled(int id, CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var request = await RequestRepo.GetByIdAsync(id, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        // Ownership guard: only the creator or an Admin may fulfill a request.
        if (request.UserId != currentUserId.Value && !User.IsAdmin())
        {
            return Forbid();
        }

        if (request.IsFulfilled)
        {
            return BadRequest(new { message = $"Donation request with ID {id} is already fulfilled." });
        }

        request.IsFulfilled = true;
        request.Status = "Fulfilled";

        RequestRepo.Update(request);
        await unitOfWork.CompleteAsync(ct);

        return NoContent();
    }

    /// <summary>
    /// <summary>
    /// Finds unfulfilled, non-cancelled, non-exchange donation requests within a specified
    /// radius (km) from the given coordinates. Results are sorted by distance ascending.
    /// </summary>
    /// <param name="lat">Caller's latitude in decimal degrees.</param>
    /// <param name="lng">Caller's longitude in decimal degrees.</param>
    /// <param name="latitude">Alias for lat.</param>
    /// <param name="longitude">Alias for lng.</param>
    /// <param name="bloodType">Optional blood type filter (e.g. "A+", "O-").</param>
    /// <param name="radiusKm">Search radius in kilometres. Defaults to 50 km.</param>
    /// <param name="maxDistanceKm">Alias for radiusKm.</param>
    [HttpGet("nearby")]
    public async Task<ActionResult<IEnumerable<NearbyDonationRequestDto>>> GetNearby(
        [FromQuery] decimal? lat = null,
        [FromQuery] decimal? lng = null,
        [FromQuery] decimal? latitude = null,
        [FromQuery] decimal? longitude = null,
        [FromQuery] string? bloodType = null,
        [FromQuery] double? radiusKm = null,
        [FromQuery] double? maxDistanceKm = null,
        CancellationToken ct = default)
    {
        var effectiveLat = lat ?? latitude;
        var effectiveLng = lng ?? longitude;

        if (!effectiveLat.HasValue || !effectiveLng.HasValue)
        {
            return BadRequest(new { message = "Latitude ('lat') and Longitude ('lng') parameters are required." });
        }

        var effectiveRadius = radiusKm ?? maxDistanceKm ?? 50.0;

        // Pull only public, active requests — IsExchange excluded here
        var requests = await RequestRepo.FindAsync(
            dr => !dr.IsFulfilled &&
                  !dr.IsCancelled &&
                  !dr.IsExchange &&
                  (string.IsNullOrEmpty(bloodType) || dr.BloodType == bloodType),
            ct);

        var nearbyRequests = requests
            .Select(dr => new
            {
                Request    = dr,
                DistanceKm = locationService.CalculateDistanceInKm(
                    effectiveLat.Value, effectiveLng.Value, dr.Latitude, dr.Longitude)
            })
            .Where(x => x.DistanceKm <= effectiveRadius)
            .OrderBy(x => x.DistanceKm)
            .Select(x => new NearbyDonationRequestDto(
                x.Request.Id,
                x.Request.PatientName,
                x.Request.BloodType,
                x.Request.UrgencyLevel,
                x.Request.HospitalName,
                x.Request.Address,
                x.Request.Latitude,
                x.Request.Longitude,
                Math.Round(x.DistanceKm, 2),
                x.Request.UserId,
                x.Request.HospitalId,
                x.Request.IsFulfilled,
                x.Request.IsExchange,
                x.Request.IsCancelled,
                x.Request.CreatedAt))
            .ToList();

        return Ok(nearbyRequests);
    }

    /// <summary>
    /// Cancels a donation request. Only the original creator may cancel.
    /// <para>
    /// Side-effects (atomic, single SaveChanges call):
    /// <list type="bullet">
    ///   <item>Request Status → "Cancelled", IsCancelled → true, CancelledAt → UtcNow.</item>
    ///   <item>All linked <see cref="BloodDonation"/> records in "Scheduled" state → "Cancelled"
    ///         with an explanatory note appended.</item>
    /// </list>
    /// </para>
    /// <para>
    /// Affected donors may subsequently call
    /// <c>POST /api/Donations/{donationId}/proceed-general</c>
    /// to re-activate their donation as a standalone general-stock contribution.
    /// </para>
    /// </summary>
    /// <returns>
    /// A list of <see cref="CancelledRequestDonorNoticeDto"/> — one entry per affected donor.
    /// The API caller should relay these notices to the respective donors.
    /// </returns>
    [HttpPost("{id:int}/cancel")]
    public async Task<ActionResult<IEnumerable<CancelledRequestDonorNoticeDto>>> Cancel(
        int id,
        CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var request = await RequestRepo.GetByIdAsync(id, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        // Ownership guard: only the creator may cancel their own request
        if (request.UserId != currentUserId.Value)
        {
            return Forbid();
        }

        if (request.IsCancelled)
        {
            return BadRequest(new { message = $"Donation request with ID {id} is already cancelled." });
        }

        if (request.IsFulfilled)
        {
            return BadRequest(new
            {
                message = $"Donation request with ID {id} is already fulfilled and cannot be cancelled."
            });
        }

        // ── 1. Soft-cancel the request ──────────────────────────────────────────────
        request.IsCancelled = true;
        request.CancelledAt = DateTime.UtcNow;
        request.Status      = "Cancelled";
        RequestRepo.Update(request);

        // ── 2. Cascade to all linked "Scheduled" donations ──────────────────────────
        var donationRepo      = unitOfWork.Repository<BloodDonation>();
        var affectedDonations = await donationRepo.FindAsync(
            d => d.DonationRequestId == id && d.Status == "Scheduled",
            ct);

        const string cancellationNote =
            "The donation request you accepted has been cancelled by the requester. " +
            "Your donation has been set to Cancelled. You may call " +
            "POST /api/Donations/{donationId}/proceed-general to donate to general hospital blood stock instead.";

        foreach (var donation in affectedDonations)
        {
            donation.Status = "Cancelled";
            // Preserve any existing notes — append rather than overwrite
            donation.Notes = string.IsNullOrWhiteSpace(donation.Notes)
                ? cancellationNote
                : $"{donation.Notes} | {cancellationNote}";
            donationRepo.Update(donation);
        }

        // ── 3. Commit everything atomically ─────────────────────────────────────────
        await unitOfWork.CompleteAsync(ct);

        // ── 4. Return notices for every affected donor ───────────────────────────────
        var notices = affectedDonations
            .Select(d => new CancelledRequestDonorNoticeDto(
                d.Id,
                d.UserId,
                id,
                cancellationNote,
                d.Status))
            .ToList();

        return Ok(notices);
    }

    /// <summary>
    /// Hospital/Admin cancellation endpoint with intelligent donor rerouting.
    /// <para>
    /// When a donor is in-transit:
    /// <list type="bullet">
    ///   <item><strong>Scenario A (Rerouted):</strong> Finds a nearby pending request for the same blood type
    ///         and automatically reassigns the donor, sending SignalR + Email notifications with new destination.</item>
    ///   <item><strong>Scenario B (FallbackToInventory):</strong> No nearby match found — directs the donor
    ///         to continue to the original hospital for a general blood inventory donation.</item>
    /// </list>
    /// </para>
    /// </summary>
    [HttpPost("requests/{requestId:int}/cancel")]
    [HttpPost("{requestId:int}/staff-cancel")]
    [HttpPost("/api/requests/{requestId:int}/cancel")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    [ProducesResponseType(typeof(CancelRequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CancelRequestResponseDto>> CancelRequest(
        int requestId,
        [FromBody] CancelRequestDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var callerHospitalId = User.GetHospitalId();
        var isAdmin = User.IsAdmin();

        try
        {
            var result = await donationRequestService.CancelRequestAsync(
                requestId,
                dto,
                callerHospitalId,
                isAdmin,
                ct);

            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Allows an authenticated donor to respond to a donation request by accepting or rejecting it.
    /// Updates the request status accordingly ("Accepted" or "Rejected") and notifies the requester.
    /// When accepted, a scheduled BloodDonation record is automatically created for the donor.
    /// </summary>
    /// <param name="id">Donation request identifier.</param>
    /// <param name="dto">Response payload containing the decision ("Accept" or "Reject") and optional notes.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("{id:int}/respond")]
    [ProducesResponseType(typeof(DonorResponseResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DonorResponseResultDto>> Respond(
        int id,
        [FromBody] DonorResponseRequestDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var donor = await UserRepo.GetByIdAsync(currentUserId.Value, ct);
        if (donor is null)
        {
            return Unauthorized(new { message = $"User with ID {currentUserId.Value} does not exist." });
        }

        if (!donor.IsActive)
        {
            return BadRequest(new { message = "Donor account is currently deactivated." });
        }

        var request = await RequestRepo.GetByIdAsync(id, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        if (request.UserId == currentUserId.Value)
        {
            return BadRequest(new { message = "You cannot respond to your own donation request." });
        }

        if (request.IsCancelled || string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = $"Donation request with ID {id} has already been cancelled." });
        }

        if (request.IsFulfilled || string.Equals(request.Status, "Fulfilled", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = $"Donation request with ID {id} has already been fulfilled." });
        }

        if (request.ExpiresAt.HasValue && request.ExpiresAt.Value < DateTime.UtcNow)
        {
            return BadRequest(new { message = $"Donation request with ID {id} has expired." });
        }

        if (!dto.Accepts && !dto.Rejects)
        {
            return BadRequest(new { message = "Invalid response. You must specify 'Accept' or 'Reject'." });
        }

        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var now = DateTime.UtcNow;

        if (dto.Accepts)
        {
            // Validate medical history blockers
            if (!string.IsNullOrWhiteSpace(donor.MedicalHistory) &&
                (donor.MedicalHistory.Contains("ineligible", StringComparison.OrdinalIgnoreCase) ||
                 donor.MedicalHistory.Contains("chronic", StringComparison.OrdinalIgnoreCase) ||
                 donor.MedicalHistory.Contains("hepatitis", StringComparison.OrdinalIgnoreCase) ||
                 donor.MedicalHistory.Contains("hiv", StringComparison.OrdinalIgnoreCase) ||
                 donor.MedicalHistory.Contains("blocker", StringComparison.OrdinalIgnoreCase)))
            {
                return BadRequest(new { message = "Donor is not eligible to donate due to recorded medical restrictions in profile." });
            }

            // Enforce 90-day cooldown period between completed donations
            var previousDonations = await donationRepo.FindAsync(
                d => d.UserId == currentUserId.Value && d.Status == "Completed",
                ct);

            var lastCompletedDonation = previousDonations.OrderByDescending(d => d.DonationDate).FirstOrDefault();
            if (lastCompletedDonation is not null)
            {
                var daysSinceLast = (now - lastCompletedDonation.DonationDate).TotalDays;
                if (daysSinceLast < 90.0)
                {
                    var daysRemaining = (int)Math.Ceiling(90.0 - daysSinceLast);
                    var nextEligible = lastCompletedDonation.DonationDate.AddDays(90);
                    return BadRequest(new
                    {
                        message = $"Donor is not eligible to donate. A minimum 90-day recovery period is required between donations. You will be eligible again on {nextEligible:yyyy-MM-dd} ({daysRemaining} days remaining).",
                        nextEligibleDate = nextEligible,
                        daysRemaining = daysRemaining
                    });
                }
            }

            // Guard against duplicate active acceptance by the same donor
            var existingScheduled = await donationRepo.FirstOrDefaultAsync(
                d => d.DonationRequestId == id && d.UserId == currentUserId.Value && d.Status == "Scheduled",
                ct);
            if (existingScheduled is not null)
            {
                return BadRequest(new { message = $"You have already accepted donation request #{id}." });
            }

            // Update request status to Accepted
            request.Status = "Accepted";
            RequestRepo.Update(request);

            // Create a scheduled BloodDonation record for the accepting donor
            var donation = new BloodDonation
            {
                UserId            = currentUserId.Value,
                DonationRequestId = request.Id,
                BloodType         = !string.IsNullOrEmpty(donor.BloodType) ? donor.BloodType : request.BloodType,
                UnitsDonated      = 1,
                DonationDate      = now,
                Status            = "Scheduled",
                Notes             = !string.IsNullOrWhiteSpace(dto.Notes)
                    ? dto.Notes
                    : $"Accepted by donor {donor.FullName} ({donor.BloodType})."
            };
            await donationRepo.AddAsync(donation, ct);

            // Notify the requester
            var requesterNotification = new Notification
            {
                UserId    = request.UserId,
                Title     = $"Donation request #{request.Id} accepted",
                Message   = $"Donor {donor.FullName} ({donor.BloodType}) has accepted your donation request for {request.PatientName}." +
                            (!string.IsNullOrWhiteSpace(dto.Notes) ? $" Notes: {dto.Notes}" : string.Empty),
                CreatedAt = now,
                IsRead    = false
            };
            await NotificationRepo.AddAsync(requesterNotification, ct);

            await unitOfWork.CompleteAsync(ct);

            // Push SignalR notification to requester
            try
            {
                await hubContext.Clients.User(request.UserId.ToString())
                    .SendAsync("ReceiveNotification", requesterNotification.Title, requesterNotification.Message, ct);
            }
            catch
            {
                // Non-critical: SignalR push is best-effort
            }

            var result = new DonorResponseResultDto(
                RequestId: request.Id,
                DonorId: currentUserId.Value,
                Status: "Accepted",
                Message: $"You have successfully accepted donation request #{request.Id} for {request.PatientName}.",
                ScheduledDonationId: donation.Id,
                RespondedAt: now,
                Request: MapToResponseDto(request)
            );

            return Ok(result);
        }
        else
        {
            // Update request status to Rejected
            request.Status = "Rejected";
            RequestRepo.Update(request);

            // Notify the requester
            var requesterNotification = new Notification
            {
                UserId    = request.UserId,
                Title     = $"Donation request #{request.Id} declined",
                Message   = $"Donor {donor.FullName} has declined the donation request for {request.PatientName}." +
                            (!string.IsNullOrWhiteSpace(dto.Notes) ? $" Reason: {dto.Notes}" : string.Empty),
                CreatedAt = now,
                IsRead    = false
            };
            await NotificationRepo.AddAsync(requesterNotification, ct);

            await unitOfWork.CompleteAsync(ct);

            // Push SignalR notification to requester
            try
            {
                await hubContext.Clients.User(request.UserId.ToString())
                    .SendAsync("ReceiveNotification", requesterNotification.Title, requesterNotification.Message, ct);
            }
            catch
            {
                // Non-critical: SignalR push is best-effort
            }

            var result = new DonorResponseResultDto(
                RequestId: request.Id,
                DonorId: currentUserId.Value,
                Status: "Rejected",
                Message: $"You have declined donation request #{request.Id} for {request.PatientName}.",
                ScheduledDonationId: null,
                RespondedAt: now,
                Request: MapToResponseDto(request)
            );

            return Ok(result);
        }
    }

    /// <summary>
    /// Convenience endpoint allowing an authenticated donor to accept a donation request.
    /// </summary>
    [HttpPost("{id:int}/accept")]
    [ProducesResponseType(typeof(DonorResponseResultDto), StatusCodes.Status200OK)]
    public Task<ActionResult<DonorResponseResultDto>> Accept(
        int id,
        [FromBody] DonorResponseRequestDto? dto,
        CancellationToken ct) =>
        Respond(id, new DonorResponseRequestDto("Accept", dto?.Notes), ct);

    /// <summary>
    /// Convenience endpoint allowing an authenticated donor to reject a donation request.
    /// </summary>
    [HttpPost("{id:int}/reject")]
    [ProducesResponseType(typeof(DonorResponseResultDto), StatusCodes.Status200OK)]
    public Task<ActionResult<DonorResponseResultDto>> Reject(
        int id,
        [FromBody] DonorResponseRequestDto? dto,
        CancellationToken ct) =>
        Respond(id, new DonorResponseRequestDto("Reject", dto?.Notes), ct);

    /// <summary>
    /// Triggers live GPS location sharing for an accepting donor to navigate to the hospital.
    /// Broadcasts real-time coordinates to the requester via SignalR and returns turn-by-turn routing details.
    /// </summary>
    /// <param name="id">Donation request identifier.</param>
    /// <param name="dto">Current live coordinates, heading, and speed.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("{id:int}/live-location")]
    [HttpPost("{id:int}/share-location")]
    [ProducesResponseType(typeof(LiveLocationNavigationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LiveLocationNavigationDto>> ShareLiveLocation(
        int id,
        [FromBody] DonorLiveLocationUpdateDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var donor = await UserRepo.GetByIdAsync(currentUserId.Value, ct);
        if (donor is null)
        {
            return Unauthorized(new { message = $"User with ID {currentUserId.Value} does not exist." });
        }

        if (!donor.IsActive)
        {
            return BadRequest(new { message = "Donor account is currently deactivated." });
        }

        var request = await RequestRepo.GetByIdAsync(id, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        if (request.IsCancelled || string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = $"Donation request with ID {id} has been cancelled." });
        }

        // Verify the donor has accepted this donation request
        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var donation = await donationRepo.FirstOrDefaultAsync(
            d => d.DonationRequestId == id && d.UserId == currentUserId.Value && (d.Status == "Scheduled" || d.Status == "Completed"),
            ct);

        if (donation is null)
        {
            return BadRequest(new
            {
                message = $"Live GPS location sharing requires an accepted request. Donor {currentUserId.Value} has not accepted donation request #{id}."
            });
        }

        // Determine donor live coordinates (use payload values or fallback to donor profile coordinates)
        var donorLat = dto.Latitude ?? donor.Latitude;
        var donorLng = dto.Longitude ?? donor.Longitude;

        if (!donorLat.HasValue || !donorLng.HasValue)
        {
            return BadRequest(new { message = "Current GPS coordinates (latitude, longitude) are required to start live location sharing." });
        }

        // Determine destination hospital or medical center coordinates
        decimal destLat;
        decimal destLng;
        string destName;
        string destAddress;
        string? destPhone = null;
        int? destinationHospitalId = null;

        if (request.HospitalId.HasValue && request.HospitalId.Value > 0)
        {
            var hospital = await HospitalRepo.GetByIdAsync(request.HospitalId.Value, ct);
            if (hospital is not null)
            {
                destinationHospitalId = hospital.Id;
                destName = hospital.Name;
                destAddress = hospital.Address;
                destPhone = hospital.PhoneNumber;
                destLat = (decimal)hospital.Latitude;
                destLng = (decimal)hospital.Longitude;
            }
            else
            {
                destName = !string.IsNullOrWhiteSpace(request.HospitalName) ? request.HospitalName : "Assigned Medical Center";
                destAddress = request.Address;
                destPhone = request.ContactPhone;
                destLat = request.Latitude;
                destLng = request.Longitude;
            }
        }
        else
        {
            destName = !string.IsNullOrWhiteSpace(request.HospitalName) ? request.HospitalName : "Assigned Medical Center";
            destAddress = request.Address;
            destPhone = request.ContactPhone;
            destLat = request.Latitude;
            destLng = request.Longitude;
        }

        // Calculate distance and estimated travel time (averaging 30 km/h in traffic)
        var distanceKm = locationService.CalculateDistanceInKm(donorLat.Value, donorLng.Value, destLat, destLng);
        var travelMinutes = (int)Math.Max(1, Math.Ceiling(distanceKm / 30.0 * 60.0));
        var now = DateTime.UtcNow;

        // Build navigation URLs
        var gmapsUrl = $"https://www.google.com/maps/dir/?api=1&origin={donorLat.Value},{donorLng.Value}&destination={destLat},{destLng}&travelmode=driving";
        var appleMapsUrl = $"https://maps.apple.com/?saddr={donorLat.Value},{donorLng.Value}&daddr={destLat},{destLng}&dirflg=d";
        var geoUri = $"geo:{destLat},{destLng}?q={destLat},{destLng}({Uri.EscapeDataString(destName)})";

        // ── 1. Update donor live coordinates and set request status to In-Transit ───
        if (dto.IsSharingActive && (request.Status == "Accepted" || request.Status == "Pending"))
        {
            request.Status = "In-Transit";
            RequestRepo.Update(request);
        }

        // Update donor's current position in the database
        donor.Latitude = donorLat.Value;
        donor.Longitude = donorLng.Value;
        UserRepo.Update(donor);
        await unitOfWork.CompleteAsync(ct);

        // Prepare live tracking payload
        var liveData = new LiveLocationNavigationDto(
            RequestId: request.Id,
            DonationId: donation.Id,
            DonorId: donor.Id,
            DonorName: donor.FullName,
            DonorBloodType: donor.BloodType,
            IsSharingActive: dto.IsSharingActive,
            DonorLatitude: donorLat.Value,
            DonorLongitude: donorLng.Value,
            Heading: dto.Heading,
            SpeedKmh: dto.SpeedKmh,
            Destination: new DestinationHospitalDto(
                HospitalId: destinationHospitalId,
                Name: destName,
                Address: destAddress,
                PhoneNumber: destPhone,
                Latitude: destLat,
                Longitude: destLng
            ),
            DistanceKm: distanceKm,
            EstimatedTravelMinutes: travelMinutes,
            GoogleMapsUrl: gmapsUrl,
            AppleMapsUrl: appleMapsUrl,
            GeoUri: geoUri,
            SharedAtUtc: now,
            StatusMessage: dto.IsSharingActive
                ? $"Live GPS sharing active. Heading to {destName} ({distanceKm:F1} km away, ~{travelMinutes} min)."
                : "Live GPS sharing paused."
        );

        // Broadcast live GPS update to requester via SignalR
        try
        {
            await hubContext.Clients.User(request.UserId.ToString())
                .SendAsync("ReceiveDonorLiveLocation", liveData, ct);
            await hubContext.Clients.Group($"request_{request.Id}")
                .SendAsync("ReceiveDonorLiveLocation", liveData, ct);
        }
        catch
        {
            // Non-critical: SignalR delivery is best-effort
        }

        return Ok(liveData);
    }

    /// <summary>
    /// Retrieves current live GPS tracking and navigation details for an accepted donation request.
    /// </summary>
    [HttpGet("{id:int}/live-location")]
    [ProducesResponseType(typeof(LiveLocationNavigationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LiveLocationNavigationDto>> GetLiveLocation(int id, CancellationToken ct)
    {
        var request = await RequestRepo.GetByIdAsync(id, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var donation = await donationRepo.FirstOrDefaultAsync(
            d => d.DonationRequestId == id && (d.Status == "Scheduled" || d.Status == "Completed"),
            ct);

        if (donation is null)
        {
            return BadRequest(new { message = $"Donation request #{id} does not have an active accepted donor." });
        }

        var donor = await UserRepo.GetByIdAsync(donation.UserId, ct);
        if (donor is null || !donor.Latitude.HasValue || !donor.Longitude.HasValue)
        {
            return BadRequest(new { message = "Donor location is currently unavailable." });
        }

        return await ShareLiveLocation(id, new DonorLiveLocationUpdateDto(
            Latitude: donor.Latitude,
            Longitude: donor.Longitude,
            IsSharingActive: true
        ), ct);
    }

    /// <summary>
    /// Persists donor's real-time GPS location updates to the database via ILocationService
    /// and broadcasts the live coordinates to the tracking group via LocationHub.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    /// <param name="dto">GPS location coordinates (Latitude and Longitude).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("requests/{requestId:int}/location")]
    [HttpPost("{requestId:int}/location")]
    [HttpPost("/api/requests/{requestId:int}/location")]
    [ProducesResponseType(typeof(LocationUpdateResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LocationUpdateResponseDto>> UpdateLocation(
        int requestId,
        [FromBody] LocationUpdateDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var request = await RequestRepo.GetByIdAsync(requestId, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {requestId} was not found." });
        }

        // Verify that the donor has accepted this donation request
        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var donation = await donationRepo.FirstOrDefaultAsync(
            d => d.DonationRequestId == requestId && d.UserId == currentUserId.Value &&
                 (d.Status == "Scheduled" || d.Status == "Completed"),
            ct);

        if (donation is null)
        {
            return BadRequest(new
            {
                message = $"Donor {currentUserId.Value} has not accepted donation request #{requestId}."
            });
        }

        // Persist donor's updated GPS coordinates to the database via ILocationService
        var updated = await locationService.UpdateDonorLocationAsync(currentUserId.Value, dto.Latitude, dto.Longitude, ct);
        if (!updated)
        {
            return NotFound(new { message = $"Donor with ID {currentUserId.Value} could not be updated." });
        }

        // Broadcast real-time coordinates to the SignalR LocationHub tracking group
        var groupName = $"request_{requestId}";
        await locationHubContext.Clients.Group(groupName)
            .SendAsync("ReceiveLocation", requestId.ToString(), dto.Latitude, dto.Longitude, ct);

        var response = new LocationUpdateResponseDto(
            RequestId: requestId,
            DonorId: currentUserId.Value,
            Latitude: dto.Latitude,
            Longitude: dto.Longitude,
            UpdatedAtUtc: DateTime.UtcNow,
            Message: "Donor location successfully updated and broadcasted."
        );

        return Ok(response);
    }

    // ── Private mapper ──────────────────────────────────────────────────────────────

    private static DonationRequestResponseDto MapToResponseDto(DonationRequest dr) =>
        new(
            dr.Id,
            dr.UserId,
            dr.PatientName,
            dr.BloodType,
            dr.HospitalId,
            dr.UrgencyLevel,
            dr.IsFulfilled,
            dr.IsExchange,
            dr.IsCancelled,
            dr.Latitude,
            dr.Longitude,
            dr.CreatedAt,
            dr.ExpiresAt,
            dr.Status,
            dr.UnitsNeeded,
            dr.Notes
        );

    // ── Notification broadcast ───────────────────────────────────────────────────────

    /// <summary>
    /// Finds all registered users who:
    /// <list type="bullet">
    ///   <item>Share the blood type required by <paramref name="request"/>.</item>
    ///   <item>Have geolocation data set on their profile.</item>
    ///   <item>Are within <see cref="BroadcastRadiusKm"/> of the request location.</item>
    ///   <item>Are not the request creator themselves.</item>
    /// </list>
    /// Then bulk-inserts a <see cref="Notification"/> for each matched donor and pushes real-time SignalR alerts.
    /// </summary>
    private const double BroadcastRadiusKm = 50.0;

    private async Task BroadcastNewRequestNotificationsAsync(
        DonationRequest request,
        int creatorUserId,
        CancellationToken ct)
    {
        // Fetch only donors with a matching blood type and a known location
        var matchingDonors = await UserRepo.FindAsync(
            u => u.BloodType == request.BloodType &&
                 u.Id != creatorUserId &&
                 u.Latitude.HasValue &&
                 u.Longitude.HasValue,
            ct);

        var title   = $"New {request.BloodType} blood request nearby";
        var urgency = request.UrgencyLevel.ToUpperInvariant();
        var message = $"[{urgency}] {request.PatientName} needs {request.BloodType} blood" +
                      (string.IsNullOrWhiteSpace(request.HospitalName)
                          ? $" at {request.Address}."
                          : $" at {request.HospitalName}.");

        foreach (var donor in matchingDonors)
        {
            // Guard: donor.Latitude / Longitude are nullable — already filtered above
            var distanceKm = locationService.CalculateDistanceInKm(
                donor.Latitude!.Value,
                donor.Longitude!.Value,
                request.Latitude,
                request.Longitude);

            if (distanceKm > BroadcastRadiusKm)
                continue;

            var fullMessage = $"{message} ({distanceKm:F1} km away — Request #{request.Id})";

            await NotificationRepo.AddAsync(new Notification
            {
                UserId  = donor.Id,
                Title   = title,
                Message = fullMessage
            }, ct);

            // Push real-time alert via SignalR
            var pushPayload = new
            {
                requestId = request.Id,
                patientName = request.PatientName,
                bloodType = request.BloodType,
                urgencyLevel = request.UrgencyLevel,
                distanceKm = Math.Round(distanceKm, 1),
                hospitalName = request.HospitalName,
                address = request.Address,
                createdAt = DateTime.UtcNow
            };

            _ = hubContext.Clients.User(donor.Id.ToString()).SendAsync("UrgentBloodRequestAlert", pushPayload, ct);
            _ = hubContext.Clients.Group($"user_{donor.Id}").SendAsync("UrgentBloodRequestAlert", pushPayload, ct);
        }

        // Broadcast to general urgent-requests topic group
        var generalPayload = new
        {
            requestId = request.Id,
            patientName = request.PatientName,
            bloodType = request.BloodType,
            urgencyLevel = request.UrgencyLevel,
            latitude = request.Latitude,
            longitude = request.Longitude,
            createdAt = DateTime.UtcNow
        };

        _ = hubContext.Clients.Group("urgent-requests").SendAsync("UrgentBloodRequestAlert", generalPayload, ct);
    }

    /// <summary>
    /// Finalizes the blood donation flow by transitioning request status to Completed,
    /// updating the donor's cooldown eligibility date, and automatically adding the donated blood to hospital inventory.
    /// Restricted to Hospital and Admin roles.
    /// </summary>
    /// <param name="requestId">Unique donation request identifier.</param>
    /// <param name="dto">Completion payload with units donated and optional notes.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("requests/{requestId:int}/complete")]
    [HttpPost("{requestId:int}/complete")]
    [HttpPost("/api/requests/{requestId:int}/complete")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    [ProducesResponseType(typeof(CompleteDonationResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CompleteDonationResponseDto>> CompleteDonation(
        int requestId,
        [FromBody] CompleteDonationDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var callerHospitalId = User.GetHospitalId();
        var isAdmin = User.IsAdmin();

        try
        {
            var result = await donationRequestService.CompleteDonationAsync(
                requestId,
                dto,
                callerHospitalId,
                isAdmin,
                ct);

            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
