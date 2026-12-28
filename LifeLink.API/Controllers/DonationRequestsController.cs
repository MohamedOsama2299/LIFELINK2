using System.Data;
using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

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
    [EnableRateLimiting("request-create-limiter")]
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

        Hospital? targetHospital = null;
        if (targetHospitalId.HasValue)
        {
            targetHospital = await HospitalRepo.GetByIdAsync(targetHospitalId.Value, ct);
            if (targetHospital is null)
            {
                return BadRequest(new { message = $"Hospital with ID {targetHospitalId.Value} does not exist." });
            }
        }

        if (!BloodTypes.IsValid(dto.BloodTypeRequired))
        {
            return BadRequest(new
            {
                message = $"Invalid blood type '{dto.BloodTypeRequired}'. Accepted values are: {string.Join(", ", BloodTypes.All)}."
            });
        }

        if (!UrgencyLevels.TryNormalize(dto.UrgencyLevel, out var normalizedUrgency))
        {
            return BadRequest(new
            {
                message = $"Invalid urgency level '{dto.UrgencyLevel}'. Accepted values are: {string.Join(", ", UrgencyLevels.AcceptedInputs)}."
            });
        }

        if (dto.ExpiresAt.HasValue && dto.ExpiresAt.Value <= DateTime.UtcNow)
        {
            return BadRequest(new { message = "ExpiresAt must be in the future." });
        }

        var normalizedBloodType = BloodTypes.Normalize(dto.BloodTypeRequired);
        var resolvedHospitalName = !string.IsNullOrWhiteSpace(dto.HospitalName)
            ? dto.HospitalName.Trim()
            : targetHospital?.Name;
        var resolvedAddress = !string.IsNullOrWhiteSpace(dto.Address)
            ? dto.Address.Trim()
            : (targetHospital?.Address ?? string.Empty);
        var resolvedPhone = !string.IsNullOrWhiteSpace(dto.ContactPhone)
            ? dto.ContactPhone.Trim()
            : targetHospital?.PhoneNumber;

        var request = new DonationRequest
        {
            UserId    = currentUserId.Value,
            PatientName = dto.PatientName,
            BloodType   = normalizedBloodType,
            HospitalId  = targetHospitalId,
            HospitalName = resolvedHospitalName,
            Address     = resolvedAddress,
            ContactPhone = resolvedPhone,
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
        await unitOfWork.CompleteAsync(ct);

        // ── Fan-out notifications to nearby matching donors (public requests only) ───
        // Exchange requests are private arrangements — no broadcast.
        if (!request.IsExchange)
        {
            await BroadcastNewRequestNotificationsAsync(request, currentUserId.Value, ct);
            await unitOfWork.CompleteAsync(ct);

            if (request.UrgencyLevel == UrgencyLevels.Critical || request.UrgencyLevel == UrgencyLevels.Urgent)
            {
                _ = hubContext.Clients.Group("admins").SendAsync("EmergencyCreated", new
                {
                    id = request.Id,
                    code = $"EMG-{request.Id:D5}",
                    bloodType = request.BloodType,
                    severity = request.UrgencyLevel,
                    status = "Active",
                    hospitalName = request.HospitalName ?? "Unspecified",
                    createdAt = request.CreatedAt
                }, ct);
            }
        }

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
        var now = DateTime.UtcNow;
        var requests = await RequestRepo.FindAsync(
            dr => !dr.IsFulfilled &&
                  !dr.IsCancelled &&
                  !dr.IsExchange &&
                  (!dr.ExpiresAt.HasValue || dr.ExpiresAt.Value > now),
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

        if (request.IsCancelled)
        {
            return BadRequest(new { message = $"Donation request with ID {id} has been cancelled and cannot be fulfilled." });
        }

        if (request.IsFulfilled)
        {
            return BadRequest(new { message = $"Donation request with ID {id} is already fulfilled." });
        }

        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var now = DateTime.UtcNow;
        var notificationsToPush = new List<(int UserId, string Title, string Message)>();

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var activeDonations = await donationRepo.FindAsync(
                d => d.DonationRequestId == id &&
                     (d.Status == DonationStatuses.Pending ||
                      d.Status == DonationStatuses.Scheduled ||
                      d.Status == DonationStatuses.InTransit ||
                      d.Status == DonationStatuses.Active),
                ct);

            foreach (var activeDonation in activeDonations)
            {
                activeDonation.Status = DonationStatuses.Cancelled;
                activeDonation.UpdatedAt = now;
                activeDonation.Notes = string.IsNullOrWhiteSpace(activeDonation.Notes)
                    ? $"Cancelled automatically because request #{id} was marked fulfilled."
                    : $"{activeDonation.Notes} | Cancelled automatically because request #{id} was marked fulfilled.";
                donationRepo.Update(activeDonation);

                var notifTitle = $"Donation request #{id} fulfilled";
                var notifMessage = $"Donation request #{id} for {request.PatientName} has been marked as fulfilled. Your scheduled donation has been cancelled so you are free to respond to other requests.";
                await NotificationRepo.AddAsync(new Notification
                {
                    UserId = activeDonation.UserId,
                    Title = notifTitle,
                    Message = notifMessage,
                    CreatedAt = now,
                    IsRead = false
                }, ct);
                notificationsToPush.Add((activeDonation.UserId, notifTitle, notifMessage));
            }

            request.IsFulfilled = true;
            request.Status = "Fulfilled";
            request.CompletedAt = now;
            request.UpdatedAt = now;

            RequestRepo.Update(request);
            await unitOfWork.CompleteAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }

        foreach (var item in notificationsToPush)
        {
            try
            {
                await hubContext.Clients.User(item.UserId.ToString())
                    .SendAsync("ReceiveNotification", item.Title, item.Message, ct);
            }
            catch
            {
                // Non-critical: SignalR push is best-effort
            }
        }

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

        // Pull only public, active, non-expired requests — IsExchange excluded here
        var now = DateTime.UtcNow;
        var requests = await RequestRepo.FindAsync(
            dr => !dr.IsFulfilled &&
                  !dr.IsCancelled &&
                  !dr.IsExchange &&
                  (!dr.ExpiresAt.HasValue || dr.ExpiresAt.Value > now) &&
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

        // ── 2. Cascade to all linked active donations ───────────────────────────────
        var donationRepo      = unitOfWork.Repository<BloodDonation>();
        var affectedDonations = await donationRepo.FindAsync(
            d => d.DonationRequestId == id &&
                 (d.Status == DonationStatuses.Pending ||
                  d.Status == DonationStatuses.Scheduled ||
                  d.Status == DonationStatuses.InTransit ||
                  d.Status == DonationStatuses.Active),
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
    [HttpPost("{requestId:int}/staff-cancel")]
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

        var result = await donationRequestService.CancelRequestAsync(
            requestId,
            dto,
            callerHospitalId,
            isAdmin,
            ct);

        return Ok(result);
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
            var donation = await donationRequestService.CreateAcceptedDonationAsync(
                currentUserId.Value,
                id,
                DonationStatuses.Scheduled,
                1,
                dto.Notes,
                ct);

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

            request.Status = "Accepted";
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
            // Per-donor decline: notify requester without mutating shared request.Status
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
            d => d.DonationRequestId == id &&
                 d.UserId == currentUserId.Value &&
                 (d.Status == DonationStatuses.Pending ||
                  d.Status == DonationStatuses.Scheduled ||
                  d.Status == DonationStatuses.InTransit ||
                  d.Status == DonationStatuses.Completed),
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
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LiveLocationNavigationDto>> GetLiveLocation(int id, CancellationToken ct)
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

        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var donation = await donationRepo.FirstOrDefaultAsync(
            d => d.DonationRequestId == id &&
                 (d.Status == DonationStatuses.Pending ||
                  d.Status == DonationStatuses.Scheduled ||
                  d.Status == DonationStatuses.InTransit ||
                  d.Status == DonationStatuses.Completed),
            ct);

        if (donation is null)
        {
            return BadRequest(new { message = $"Donation request #{id} does not have an active accepted donor." });
        }

        var isRequester = request.UserId == currentUserId.Value;
        var isAssignedDonor = donation.UserId == currentUserId.Value;
        var isAssignedHospital = User.IsHospitalStaff() && request.HospitalId.HasValue && request.HospitalId.Value == User.GetHospitalId();
        if (!User.IsAdmin() && !isRequester && !isAssignedDonor && !isAssignedHospital)
        {
            return Forbid();
        }

        var donor = await UserRepo.GetByIdAsync(donation.UserId, ct);
        if (donor is null || !donor.Latitude.HasValue || !donor.Longitude.HasValue)
        {
            return BadRequest(new { message = "Donor location is currently unavailable." });
        }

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

        var distanceKm = locationService.CalculateDistanceInKm(donor.Latitude.Value, donor.Longitude.Value, destLat, destLng);
        var travelMinutes = (int)Math.Max(1, Math.Ceiling(distanceKm / 30.0 * 60.0));
        var gmapsUrl = $"https://www.google.com/maps/dir/?api=1&origin={donor.Latitude.Value},{donor.Longitude.Value}&destination={destLat},{destLng}&travelmode=driving";
        var appleMapsUrl = $"https://maps.apple.com/?saddr={donor.Latitude.Value},{donor.Longitude.Value}&daddr={destLat},{destLng}&dirflg=d";
        var geoUri = $"geo:{destLat},{destLng}?q={destLat},{destLng}({Uri.EscapeDataString(destName)})";

        var liveData = new LiveLocationNavigationDto(
            RequestId: request.Id,
            DonationId: donation.Id,
            DonorId: donor.Id,
            DonorName: donor.FullName,
            DonorBloodType: donor.BloodType,
            IsSharingActive: string.Equals(request.Status, "In-Transit", StringComparison.OrdinalIgnoreCase),
            DonorLatitude: donor.Latitude.Value,
            DonorLongitude: donor.Longitude.Value,
            Heading: null,
            SpeedKmh: null,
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
            SharedAtUtc: DateTime.UtcNow,
            StatusMessage: $"Heading to {destName} ({distanceKm:F1} km away, ~{travelMinutes} min)."
        );

        return Ok(liveData);
    }

    /// <summary>
    /// Persists donor's real-time GPS location updates to the database via ILocationService
    /// and broadcasts the live coordinates to the tracking group via LocationHub.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    /// <param name="dto">GPS location coordinates (Latitude and Longitude).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("{requestId:int}/location")]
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
                 (d.Status == DonationStatuses.Pending ||
                  d.Status == DonationStatuses.Scheduled ||
                  d.Status == DonationStatuses.InTransit ||
                  d.Status == DonationStatuses.Completed),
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
        var cooldownCutoff = DateTime.UtcNow.AddDays(-90);
        var candidateDonors = await UserRepo.FindAsync(
            u => u.IsActive &&
                 u.Role == AppRoles.Donor &&
                 u.Id != creatorUserId &&
                 u.Latitude.HasValue &&
                 u.Longitude.HasValue &&
                 (!u.LastDonationDate.HasValue || u.LastDonationDate.Value <= cooldownCutoff),
            ct);

        var matchingDonors = candidateDonors
            .Where(u => BloodTypes.IsValid(u.BloodType) &&
                        BloodCompatibility.IsRbcCompatible(u.BloodType, request.BloodType) &&
                        !LifeLink.BLL.Services.EligibilityService.HasMedicalBlockerCore(u.MedicalHistory))
            .ToList();

        var title   = $"New {request.BloodType} blood request nearby";
        var urgency = request.UrgencyLevel.ToUpperInvariant();
        var message = $"[{urgency}] {request.PatientName} needs {request.BloodType} blood" +
                      (string.IsNullOrWhiteSpace(request.HospitalName)
                          ? $" at {request.Address}."
                          : $" at {request.HospitalName}.");

        var notifications = new List<Notification>();
        var pushTargets = new List<(int DonorId, object Payload)>();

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

            notifications.Add(new Notification
            {
                UserId  = donor.Id,
                Title   = title,
                Message = fullMessage
            });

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
            pushTargets.Add((donor.Id, pushPayload));
        }

        if (notifications.Count > 0)
        {
            await NotificationRepo.AddRangeAsync(notifications, ct);
        }

        foreach (var target in pushTargets)
        {
            _ = hubContext.Clients.User(target.DonorId.ToString()).SendAsync("UrgentBloodRequestAlert", target.Payload, ct);
            _ = hubContext.Clients.Group($"user_{target.DonorId}").SendAsync("UrgentBloodRequestAlert", target.Payload, ct);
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
    [HttpPost("{requestId:int}/complete")]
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

        var result = await donationRequestService.CompleteDonationAsync(
            requestId,
            dto,
            callerHospitalId,
            isAdmin,
            ct);

        return Ok(result);
    }

    /// <summary>
    /// Verifies a blood donation request using a hospital QR code token and transitions it to Completed/Fulfilled.
    /// </summary>
    [HttpPost("{id:int}/verify-qr")]
    [ProducesResponseType(typeof(VerifyQrResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<VerifyQrResultDto>> VerifyQr(
        int id,
        [FromBody] VerifyQrRequestDto dto,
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

        var request = await RequestRepo.GetByIdAsync(id, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {id} was not found." });
        }

        if (request.IsCancelled || string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = $"Donation request #{id} has been cancelled." });
        }

        if (request.IsFulfilled || string.Equals(request.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = $"Donation request #{id} is already completed." });
        }

        var isAdmin = User.IsAdmin();
        var isHospitalStaff = User.IsHospitalStaff();
        var callerHospitalId = User.GetHospitalId();

        var isAssignedDonor = (await unitOfWork.Repository<BloodDonation>().FirstOrDefaultAsync(
            d => d.DonationRequestId == id &&
                 d.UserId == currentUserId.Value &&
                 (d.Status == DonationStatuses.Pending ||
                  d.Status == DonationStatuses.Scheduled ||
                  d.Status == DonationStatuses.InTransit ||
                  d.Status == DonationStatuses.Active),
            ct)) is not null;

        if (!isAdmin && !isAssignedDonor && !(isHospitalStaff && callerHospitalId.HasValue && request.HospitalId == callerHospitalId.Value))
        {
            return Forbid();
        }

        var submittedToken = dto.QrToken.Trim();
        if (!string.IsNullOrWhiteSpace(request.QrToken) &&
            !string.Equals(request.QrToken, submittedToken, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Invalid QR token for this donation request." });
        }

        var completeResult = await donationRequestService.CompleteDonationAsync(
            id,
            new CompleteDonationDto(dto.UnitsDonated ?? 1, dto.Notes),
            callerHospitalId ?? request.HospitalId,
            isAdmin: true,
            ct);

        var verifiedAt = DateTime.UtcNow;
        var updatedRequest = await RequestRepo.GetByIdAsync(id, ct);
        if (updatedRequest is not null)
        {
            updatedRequest.QrToken = submittedToken;
            updatedRequest.QrVerifiedAtUtc = verifiedAt;
            RequestRepo.Update(updatedRequest);
            await unitOfWork.CompleteAsync(ct);
        }

        return Ok(new VerifyQrResultDto(
            RequestId: id,
            Status: completeResult.Status,
            IsFulfilled: true,
            VerifiedAtUtc: verifiedAt,
            Message: "QR verification completed successfully."
        ));
    }
}
