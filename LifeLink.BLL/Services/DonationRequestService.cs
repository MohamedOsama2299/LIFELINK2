using System.Data;
using System.Net;
using LifeLink.BLL.Hubs;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service implementation for blood donation request lifecycle operations.
/// </summary>
public class DonationRequestService(
    IUnitOfWork unitOfWork,
    IBloodInventoryService bloodInventoryService,
    IBackgroundEmailDispatcher backgroundEmailDispatcher,
    IEligibilityService eligibilityService,
    IHubContext<NotificationHub> notificationHub) : IDonationRequestService
{
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();
    private IGenericRepository<BloodDonation> DonationRepo => unitOfWork.Repository<BloodDonation>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();
    private IGenericRepository<Notification> NotificationRepo => unitOfWork.Repository<Notification>();

    public async Task<BloodDonation> CreateAcceptedDonationAsync(
        int donorUserId,
        int donationRequestId,
        string initialDonationStatus,
        int unitsDonated,
        string? notes,
        CancellationToken ct = default)
    {
        var donor = await UserRepo.GetByIdAsync(donorUserId, ct)
            ?? throw new UnauthorizedException($"User with ID {donorUserId} does not exist.");

        if (!donor.IsActive)
        {
            throw new BadRequestException("Donor account is currently deactivated.");
        }

        var eligibility = await eligibilityService.GetEligibilityDetailsAsync(donorUserId, ct);
        if (!eligibility.IsEligible)
        {
            throw new BadRequestException(eligibility.ReasonMessage);
        }

        var request = await RequestRepo.GetByIdAsync(donationRequestId, ct)
            ?? throw new NotFoundException($"Donation request with ID {donationRequestId} was not found.");

        if (request.UserId == donorUserId)
        {
            throw new BadRequestException("You cannot donate to your own donation request.");
        }

        if (request.IsCancelled || string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException($"Donation request with ID {donationRequestId} has already been cancelled.");
        }

        if (request.IsFulfilled || string.Equals(request.Status, "Fulfilled", StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException($"Donation request with ID {donationRequestId} has already been fulfilled.");
        }

        if (request.ExpiresAt.HasValue && request.ExpiresAt.Value <= DateTime.UtcNow)
        {
            throw new BadRequestException($"Donation request with ID {donationRequestId} has expired.");
        }

        var donorBloodType = !string.IsNullOrWhiteSpace(donor.BloodType) ? donor.BloodType : request.BloodType;
        if (!BloodTypes.IsValid(donorBloodType) || !BloodCompatibility.IsRbcCompatible(donorBloodType, request.BloodType))
        {
            throw new BadRequestException(
                $"Donor blood type '{donorBloodType}' is not compatible with requested blood type '{request.BloodType}'.");
        }

        var now = DateTime.UtcNow;
        await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var requestInTransaction = await RequestRepo.GetByIdAsync(donationRequestId, ct)
                ?? throw new NotFoundException($"Donation request #{donationRequestId} no longer exists.");

            if (requestInTransaction.IsCancelled || requestInTransaction.IsFulfilled ||
                string.Equals(requestInTransaction.Status, "Accepted", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(requestInTransaction.Status, "In-Transit", StringComparison.OrdinalIgnoreCase))
            {
                throw new ConflictException($"Donation request #{donationRequestId} is no longer available for acceptance.");
            }

            var activeForRequest = await DonationRepo.FirstOrDefaultAsync(
                d => d.DonationRequestId == donationRequestId &&
                     (d.Status == DonationStatuses.Pending ||
                      d.Status == DonationStatuses.Scheduled ||
                      d.Status == DonationStatuses.InTransit ||
                      d.Status == DonationStatuses.Active),
                ct);
            if (activeForRequest is not null)
            {
                throw new ConflictException($"Donation request #{donationRequestId} already has an active donor.");
            }

            var activeForDonor = await DonationRepo.FirstOrDefaultAsync(
                d => d.UserId == donorUserId &&
                     (d.Status == DonationStatuses.Pending ||
                      d.Status == DonationStatuses.Scheduled ||
                      d.Status == DonationStatuses.InTransit ||
                      d.Status == DonationStatuses.Active),
                ct);
            if (activeForDonor is not null)
            {
                throw new ConflictException("You already have an active donation awaiting confirmation or completion.");
            }

            requestInTransaction.Status = "Accepted";
            requestInTransaction.UpdatedAt = now;
            RequestRepo.Update(requestInTransaction);

            var publicCode = await PublicCodeGenerator.GenerateUniqueAsync(
                code => DonationRepo.Query().AnyAsync(d => d.PublicCode == code, ct));

            var donation = new BloodDonation
            {
                PublicCode = publicCode,
                UserId = donorUserId,
                DonationRequestId = requestInTransaction.Id,
                BloodType = BloodTypes.Normalize(donorBloodType),
                UnitsDonated = unitsDonated > 0 ? unitsDonated : 1,
                DonationDate = now,
                Status = initialDonationStatus,
                TargetHospitalId = requestInTransaction.HospitalId,
                Notes = !string.IsNullOrWhiteSpace(notes)
                    ? notes
                    : $"Accepted by donor {donor.FullName} ({donorBloodType})."
            };

            await DonationRepo.AddAsync(donation, ct);
            await unitOfWork.CompleteAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);

            return donation;
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw new ConflictException($"Donation request #{donationRequestId} or your donor account already has an active donation.", ex);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        for (var current = ex.InnerException; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx && (sqlEx.Number == 2601 || sqlEx.Number == 2627))
            {
                return true;
            }
        }
        return false;
    }

    public async Task<CompleteDonationResponseDto> CompleteDonationAsync(
        int requestId,
        CompleteDonationDto dto,
        int? callerHospitalId,
        bool isAdmin,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.UnitsDonated <= 0)
        {
            throw new ArgumentException("Units donated must be at least 1 unit.", nameof(dto.UnitsDonated));
        }

        // 1. Fetch Request
        var request = await RequestRepo.GetByIdAsync(requestId, ct);
        if (request is null)
        {
            throw new KeyNotFoundException($"Donation request #{requestId} not found.");
        }

        // 2. Validate current status: Pending, Accepted, or In-Transit
        var currentStatus = request.Status?.Trim() ?? string.Empty;
        var validStatuses = new[] { "Pending", "Accepted", "In-Transit", "InTransit", "InProgress", "Active" };
        var isAcceptedOrInTransit = validStatuses.Any(s => string.Equals(s, currentStatus, StringComparison.OrdinalIgnoreCase));

        if (!isAcceptedOrInTransit)
        {
            throw new InvalidOperationException(
                $"Cannot complete request #{requestId} because its current status is '{currentStatus}'. It must be in 'Accepted' or 'In-Transit' status.");
        }

        if (request.IsCancelled)
        {
            throw new InvalidOperationException($"Donation request #{requestId} was cancelled.");
        }

        // 3. Hospital authorization check
        // If request has a designated hospital, verify staff matches it unless Admin
        if (!isAdmin && request.HospitalId.HasValue)
        {
            if (!callerHospitalId.HasValue || callerHospitalId.Value != request.HospitalId.Value)
            {
                throw new ForbiddenException($"You are only authorized to manage requests for Hospital #{callerHospitalId}.");
            }
        }

        // 4. Find the scheduled/pending/active donor donation record
        var activeDonation = await DonationRepo.FirstOrDefaultAsync(
            d => d.DonationRequestId == requestId &&
                 (d.Status == DonationStatuses.Pending || d.Status == DonationStatuses.Scheduled || d.Status == DonationStatuses.Active || d.Status == DonationStatuses.InTransit),
            ct);

        if (activeDonation is null)
        {
            throw new InvalidOperationException(
                $"Donation request #{requestId} cannot be completed because no donor has accepted it.");
        }

        var donor = await UserRepo.GetByIdAsync(activeDonation.UserId, ct)
            ?? throw new InvalidOperationException(
                $"Donation request #{requestId} cannot be completed because the accepted donor was not found.");

        // Determine target hospital ID for inventory addition
        var targetHospitalId = request.HospitalId ?? activeDonation.TargetHospitalId ?? callerHospitalId;
        if (!targetHospitalId.HasValue || targetHospitalId.Value <= 0)
        {
            throw new InvalidOperationException("No valid Hospital ID could be determined for adding the donated blood inventory.");
        }

        var hospital = await HospitalRepo.GetByIdAsync(targetHospitalId.Value, ct);
        if (hospital is null)
        {
            throw new KeyNotFoundException($"Hospital #{targetHospitalId.Value} not found.");
        }

        // Hospital staff may only complete donations destined for their own hospital.
        if (!isAdmin && callerHospitalId.HasValue)
        {
            var matchesRequest = request.HospitalId.HasValue && request.HospitalId.Value == callerHospitalId.Value;
            var matchesDonation = activeDonation.TargetHospitalId.HasValue &&
                                 activeDonation.TargetHospitalId.Value == callerHospitalId.Value;
            if (!matchesRequest || !matchesDonation)
            {
                throw new ForbiddenException(
                    "You are only authorized to complete donations accepted for your hospital.");
            }
        }

        var now = DateTime.UtcNow;

        // 5. Execute within a Database Transaction
        var ownsTransaction = !unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await unitOfWork.BeginTransactionAsync(ct);
        }

        try
        {
            // Update request
            request.Status = "Completed";
            request.IsFulfilled = true;
            request.CompletedAt = now;
            request.UpdatedAt = now;
            RequestRepo.Update(request);

            // Update donation record if present
            if (activeDonation is not null)
            {
                activeDonation.Status = "Completed";
                activeDonation.DonationDate = now;
                activeDonation.UnitsDonated = dto.UnitsDonated;
                activeDonation.IsVerifiedByHospital = true;
                activeDonation.VerifiedAt = now;
                activeDonation.VerifiedByHospitalId = targetHospitalId.Value;
                if (!string.IsNullOrWhiteSpace(dto.Notes))
                {
                    activeDonation.Notes = string.IsNullOrWhiteSpace(activeDonation.Notes)
                        ? dto.Notes
                        : $"{activeDonation.Notes} | {dto.Notes}";
                }
                DonationRepo.Update(activeDonation);
            }

            // Update Donor LastDonationDate (triggers 90-day cooldown)
            if (donor is not null)
            {
                donor.LastDonationDate = now;
                donor.UpdatedAt = now;
                UserRepo.Update(donor);
            }

            // Increase Hospital Blood Stock / Inventory using the actual donated blood type
            var bloodType = !string.IsNullOrWhiteSpace(activeDonation?.BloodType)
                ? activeDonation.BloodType
                : (!string.IsNullOrWhiteSpace(donor?.BloodType) ? donor.BloodType : request.BloodType);
            var updatedInventory = await bloodInventoryService.AddStockAsync(
                targetHospitalId.Value,
                bloodType,
                dto.UnitsDonated,
                $"Donation request #{requestId} completed - Donor: {donor?.FullName ?? "Anonymous"}",
                ct);

            // Add notification to database
            if (donor is not null)
            {
                var notification = new Notification
                {
                    UserId = donor.Id,
                    Title = "Thank You for Your Blood Donation!",
                    Message = $"Your donation of {dto.UnitsDonated} unit(s) of {bloodType} blood at {hospital.Name} has been successfully completed and verified. Thank you for saving a life!",
                    CreatedAt = now,
                    IsRead = false
                };
                await NotificationRepo.AddAsync(notification, ct);
            }

            await unitOfWork.CompleteAsync(ct);
            if (ownsTransaction)
            {
                await unitOfWork.CommitTransactionAsync(ct);
            }

            // 6. Asynchronous Side-effects (SignalR + Email)
            if (donor is not null)
            {
                // SignalR push
                try
                {
                    var signalRPayload = new
                    {
                        requestId = request.Id,
                        status = "Completed",
                        unitsDonated = dto.UnitsDonated,
                        hospitalName = hospital.Name,
                        completedAt = now,
                        message = "Your donation has been verified and completed! Thank you for saving lives."
                    };

                    _ = notificationHub.Clients.User(donor.Id.ToString())
                        .SendAsync("DonationCompleted", signalRPayload, ct);
                    _ = notificationHub.Clients.Group($"user_{donor.Id}")
                        .SendAsync("ReceiveNotification", "Thank You for Your Blood Donation!", signalRPayload.message, ct);
                }
                catch
                {
                    // SignalR delivery is best-effort
                }

                // Email notification via Hangfire background job
                try
                {
                    var encodedName = WebUtility.HtmlEncode(donor.FullName);
                    var encodedHospital = WebUtility.HtmlEncode(hospital.Name);
                    var encodedBloodType = WebUtility.HtmlEncode(bloodType);
                    var emailSubject = "LifeLink - Thank You For Your Life-Saving Blood Donation!";
                    var emailHtml = $@"
                        <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; padding: 20px; border: 1px solid #e0e0e0; border-radius: 8px;'>
                            <h2 style='color: #c92a2a;'>Thank You, {encodedName}!</h2>
                            <p>We are delighted to confirm that your blood donation has been successfully processed and verified.</p>
                            <table style='width: 100%; border-collapse: collapse; margin: 20px 0;'>
                                <tr><td style='padding: 8px; font-weight: bold;'>Request ID:</td><td style='padding: 8px;'>#{request.Id}</td></tr>
                                <tr><td style='padding: 8px; font-weight: bold;'>Hospital:</td><td style='padding: 8px;'>{encodedHospital}</td></tr>
                                <tr><td style='padding: 8px; font-weight: bold;'>Blood Group:</td><td style='padding: 8px;'>{encodedBloodType}</td></tr>
                                <tr><td style='padding: 8px; font-weight: bold;'>Units Donated:</td><td style='padding: 8px;'>{dto.UnitsDonated} unit(s)</td></tr>
                                <tr><td style='padding: 8px; font-weight: bold;'>Completed Date:</td><td style='padding: 8px;'>{now:yyyy-MM-dd HH:mm} UTC</td></tr>
                            </table>
                            <p style='color: #495057;'>Your generous donation plays a vital role in saving patient lives. Per health guidelines, your next eligible donation date will be in 90 days ({now.AddDays(90):yyyy-MM-dd}).</p>
                            <p style='color: #868e96; font-size: 12px; margin-top: 30px;'>LifeLink Blood Donation Management System</p>
                        </div>";

                    backgroundEmailDispatcher.EnqueueEmail(donor.Email, emailSubject, emailHtml);
                }
                catch
                {
                    // Email enqueue is best-effort
                }
            }

            return new CompleteDonationResponseDto(
                RequestId: request.Id,
                Status: request.Status,
                CompletedAt: now,
                DonorId: donor?.Id ?? 0,
                DonorName: donor?.FullName ?? "Unknown",
                BloodType: bloodType,
                UnitsDonated: dto.UnitsDonated,
                HospitalId: hospital.Id,
                HospitalName: hospital.Name,
                UpdatedHospitalStockUnits: updatedInventory.UnitsAvailable,
                Message: $"Donation request #{request.Id} successfully completed and verified. {dto.UnitsDonated} unit(s) added to {hospital.Name} inventory."
            );
        }
        catch
        {
            if (ownsTransaction)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
            }

            throw;
        }
    }

    /// <summary>
    /// Cancels a request (Hospital/Admin) and handles an in-transit donor through Scenario A (reroute)
    /// or Scenario B (fallback to inventory). All writes run inside a single database transaction.
    /// </summary>
    public async Task<CancelRequestResponseDto> CancelRequestAsync(
        int requestId,
        CancelRequestDto dto,
        int? callerHospitalId,
        bool isAdmin,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        // ─── 1. Fetch and validate request ──────────────────────────────────────────
        var request = await RequestRepo.GetByIdAsync(requestId, ct);
        if (request is null)
        {
            throw new KeyNotFoundException($"Donation request #{requestId} not found.");
        }

        if (request.IsCancelled)
        {
            throw new InvalidOperationException($"Donation request #{requestId} is already cancelled.");
        }

        if (request.IsFulfilled || string.Equals(request.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Donation request #{requestId} is already completed and cannot be cancelled.");
        }

        // Hospital staff can only cancel requests assigned to their own hospital (unless Admin)
        if (!isAdmin && (!request.HospitalId.HasValue || !callerHospitalId.HasValue || callerHospitalId.Value != request.HospitalId.Value))
        {
            throw new ForbiddenException($"You are only authorized to manage requests for Hospital #{callerHospitalId}.");
        }

        var now = DateTime.UtcNow;

        // ─── 2. Find any active donor linked to this request ─────────────────────────
        var activeDonation = await DonationRepo.FirstOrDefaultAsync(
            d => d.DonationRequestId == requestId &&
                 (d.Status == DonationStatuses.Pending || d.Status == DonationStatuses.Scheduled || d.Status == DonationStatuses.InTransit || d.Status == DonationStatuses.Active),
            ct);

        User? donor = null;
        if (activeDonation is not null)
        {
            donor = await UserRepo.GetByIdAsync(activeDonation.UserId, ct);
        }

        // ─── 3. Determine the original hospital for fallback destination ─────────────
        Hospital? originalHospital = null;
        if (request.HospitalId.HasValue)
        {
            originalHospital = await HospitalRepo.GetByIdAsync(request.HospitalId.Value, ct);
        }

        string rerouteScenario;
        DonationRequest? newRequest = null;
        Hospital? newHospital = null;

        // ─── 4. Rerouting Logic ──────────────────────────────────────────────────────
        if (donor is not null)
        {
            var donorIsInTransit = string.Equals(request.Status, "In-Transit", StringComparison.OrdinalIgnoreCase)
                || string.Equals(activeDonation?.Status, "In-Transit", StringComparison.OrdinalIgnoreCase);

            if (donorIsInTransit && donor.Latitude.HasValue && donor.Longitude.HasValue)
            {
                // Search for a nearby pending request with the same blood type
                const double rerouteRadiusKm = 25.0;
                var bloodType = request.BloodType;

                var candidates = await RequestRepo.FindAsync(
                    r => r.Id != requestId
                         && !r.IsCancelled
                         && !r.IsFulfilled
                         && !r.IsExchange
                         && r.BloodType == bloodType
                         && (r.Status == "Pending" || r.Status == "Active")
                         && (!r.ExpiresAt.HasValue || r.ExpiresAt.Value > now),
                    ct);

                var candidateIds = candidates.Select(c => c.Id).ToHashSet();
                var busyRequestIds = candidateIds.Count > 0
                    ? (await DonationRepo.FindAsync(
                            d => d.DonationRequestId.HasValue &&
                                 candidateIds.Contains(d.DonationRequestId.Value) &&
                                 (d.Status == DonationStatuses.Pending ||
                                  d.Status == DonationStatuses.Scheduled ||
                                  d.Status == DonationStatuses.InTransit ||
                                  d.Status == DonationStatuses.Active),
                            ct))
                        .Select(d => d.DonationRequestId!.Value)
                        .ToHashSet()
                    : [];

                newRequest = candidates
                    .Where(r => !busyRequestIds.Contains(r.Id) && r.Latitude != 0 && r.Longitude != 0)
                    .Select(r => new
                    {
                        Request = r,
                        DistanceKm = CalculateDistance(
                            (double)donor.Latitude.Value, (double)donor.Longitude.Value,
                            (double)r.Latitude, (double)r.Longitude)
                    })
                    .Where(x => x.DistanceKm <= rerouteRadiusKm)
                    .OrderBy(x => x.DistanceKm)
                    .Select(x => x.Request)
                    .FirstOrDefault();

                if (newRequest is not null && newRequest.HospitalId.HasValue)
                {
                    newHospital = await HospitalRepo.GetByIdAsync(newRequest.HospitalId.Value, ct);
                }
            }

            rerouteScenario = newRequest is not null ? "Rerouted" : "FallbackToInventory";
        }
        else
        {
            rerouteScenario = "NoActiveDonor";
        }

        // ─── 5. Execute inside a Database Transaction ────────────────────────────────
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Cancel the original request
            request.IsCancelled = true;
            request.CancelledAt = now;
            request.Status = "Cancelled";
            request.Notes = string.IsNullOrWhiteSpace(request.Notes)
                ? dto.CancellationReason
                : $"{request.Notes} | [Cancelled]: {dto.CancellationReason}";
            request.UpdatedAt = now;
            RequestRepo.Update(request);

            // Update the active donation record
            if (activeDonation is not null)
            {
                activeDonation.Status = rerouteScenario switch
                {
                    "Rerouted" => "Scheduled",           // keep scheduled, just linked to new request
                    "FallbackToInventory" => "Scheduled", // still going to donate, but to general stock
                    _ => "Cancelled"
                };

                if (rerouteScenario == "Rerouted" && newRequest is not null)
                {
                    // Relink donation and target hospital atomically to the new request
                    activeDonation.DonationRequestId = newRequest.Id;
                    activeDonation.TargetHospitalId = newRequest.HospitalId;
                    activeDonation.Notes = string.IsNullOrWhiteSpace(activeDonation.Notes)
                        ? $"Rerouted from request #{requestId} to request #{newRequest.Id} by system."
                        : $"{activeDonation.Notes} | Rerouted to request #{newRequest.Id}.";

                    // Update the new request status to Accepted
                    newRequest.Status = "Accepted";
                    newRequest.UpdatedAt = now;
                    RequestRepo.Update(newRequest);
                }
                else if (rerouteScenario == "FallbackToInventory")
                {
                    // Detach from the cancelled request so the donor proceeds to general stock cleanly
                    activeDonation.DonationRequestId = null;
                    activeDonation.TargetHospitalId = originalHospital?.Id ?? request.HospitalId;
                    activeDonation.Notes = string.IsNullOrWhiteSpace(activeDonation.Notes)
                        ? $"Original request #{requestId} cancelled. Donor directed to donate to general hospital inventory."
                        : $"{activeDonation.Notes} | Fallback to general inventory donation.";
                }

                activeDonation.UpdatedAt = now;
                DonationRepo.Update(activeDonation);
            }

            // ── 5a. In-DB Notification ────────────────────────────────────────────────
            if (donor is not null)
            {
                var (notifTitle, notifMessage) = rerouteScenario switch
                {
                    "Rerouted" => (
                        "Rerouted to New Donation Request",
                        $"The request you were heading to (#{requestId}) was cancelled. " +
                        $"You have been rerouted to request #{newRequest!.Id} for patient {newRequest.PatientName} " +
                        $"at {(newHospital?.Name ?? newRequest.HospitalName ?? newRequest.Address)}. " +
                        $"Please update your navigation."),
                    _ => (
                        "Donation Request Cancelled — Please Continue to Hospital",
                        $"The request you were heading to (#{requestId}) was cancelled. " +
                        $"Please continue to {(originalHospital?.Name ?? request.HospitalName ?? request.Address)} " +
                        $"to make a general blood inventory donation. Your contribution is still needed!")
                };

                await NotificationRepo.AddAsync(new Notification
                {
                    UserId = donor.Id,
                    Title = notifTitle,
                    Message = notifMessage,
                    CreatedAt = now,
                    IsRead = false
                }, ct);
            }

            await unitOfWork.CompleteAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);

            // ─── 6. Async Side-Effects (SignalR + Email) ─────────────────────────────
            if (donor is not null)
            {
                var destHospitalName = rerouteScenario == "Rerouted"
                    ? (newHospital?.Name ?? newRequest?.HospitalName ?? newRequest?.Address ?? "New Hospital")
                    : (originalHospital?.Name ?? request.HospitalName ?? request.Address ?? "Original Hospital");

                decimal? destLat = rerouteScenario == "Rerouted"
                    ? (newHospital is not null ? (decimal)newHospital.Latitude : newRequest?.Latitude)
                    : (originalHospital is not null ? (decimal)originalHospital.Latitude : request.Latitude);

                decimal? destLng = rerouteScenario == "Rerouted"
                    ? (newHospital is not null ? (decimal)newHospital.Longitude : newRequest?.Longitude)
                    : (originalHospital is not null ? (decimal)originalHospital.Longitude : request.Longitude);

                string? mapsUrl = destLat.HasValue && destLng.HasValue
                    ? $"https://www.google.com/maps/dir/?api=1&destination={destLat.Value},{destLng.Value}&travelmode=driving"
                    : null;

                var reroutePayload = new RerouteNotificationDto(
                    OriginalRequestId: requestId,
                    NewRequestId: newRequest?.Id,
                    Scenario: rerouteScenario,
                    Message: rerouteScenario == "Rerouted"
                        ? $"Rerouted to new request #{newRequest!.Id} at {destHospitalName}."
                        : $"Please continue to {destHospitalName} for a general inventory donation.",
                    NewHospitalName: destHospitalName,
                    NewLatitude: destLat,
                    NewLongitude: destLng,
                    NewHospitalAddress: rerouteScenario == "Rerouted"
                        ? (newHospital?.Address ?? newRequest?.Address)
                        : (originalHospital?.Address ?? request.Address),
                    GoogleMapsUrl: mapsUrl,
                    NotifiedAtUtc: now
                );

                // SignalR push
                try
                {
                    _ = notificationHub.Clients.User(donor.Id.ToString())
                        .SendAsync("DonationRequestCancelled", reroutePayload, ct);
                    _ = notificationHub.Clients.Group($"user_{donor.Id}")
                        .SendAsync("ReceiveNotification", reroutePayload.Message, reroutePayload, ct);
                }
                catch { /* Best-effort */ }

                // Email notification via Hangfire background job
                try
                {
                    var encodedDonorName = WebUtility.HtmlEncode(donor.FullName);
                    var encodedPatientName = WebUtility.HtmlEncode(newRequest?.PatientName ?? string.Empty);
                    var encodedDestHospital = WebUtility.HtmlEncode(destHospitalName);
                    var encodedBloodType = WebUtility.HtmlEncode(newRequest?.BloodType ?? string.Empty);

                    var emailSubject = rerouteScenario == "Rerouted"
                        ? "LifeLink — You Have Been Rerouted to a New Donation Request"
                        : "LifeLink — Please Proceed to Hospital for General Blood Donation";

                    var emailHtml = rerouteScenario == "Rerouted"
                        ? $@"
                            <div style='font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:20px;border:1px solid #e0e0e0;border-radius:8px;'>
                                <h2 style='color:#c92a2a;'>Important Update: Request Rerouted</h2>
                                <p>Dear <strong>{encodedDonorName}</strong>,</p>
                                <p>The donation request you were heading to (<strong>#{requestId}</strong>) was cancelled by the hospital.</p>
                                <p>You have been <strong>automatically rerouted</strong> to a new nearby request:</p>
                                <table style='width:100%;border-collapse:collapse;margin:16px 0;'>
                                    <tr><td style='padding:8px;font-weight:bold;'>New Request ID:</td><td style='padding:8px;'>#{newRequest?.Id}</td></tr>
                                    <tr><td style='padding:8px;font-weight:bold;'>Patient:</td><td style='padding:8px;'>{encodedPatientName}</td></tr>
                                    <tr><td style='padding:8px;font-weight:bold;'>Hospital:</td><td style='padding:8px;'>{encodedDestHospital}</td></tr>
                                    <tr><td style='padding:8px;font-weight:bold;'>Blood Type:</td><td style='padding:8px;'>{encodedBloodType}</td></tr>
                                    {(mapsUrl is not null ? $"<tr><td style='padding:8px;font-weight:bold;'>Navigation:</td><td style='padding:8px;'><a href='{mapsUrl}'>Open in Google Maps</a></td></tr>" : "")}
                                </table>
                                <p style='color:#495057;'>Please update your navigation. Thank you for your continued generosity!</p>
                                <p style='color:#868e96;font-size:12px;margin-top:30px;'>LifeLink Blood Donation Management System</p>
                            </div>"
                        : $@"
                            <div style='font-family:Arial,sans-serif;max-width:600px;margin:0 auto;padding:20px;border:1px solid #e0e0e0;border-radius:8px;'>
                                <h2 style='color:#c92a2a;'>Important Update: Continue to Hospital</h2>
                                <p>Dear <strong>{encodedDonorName}</strong>,</p>
                                <p>The donation request you were heading to (<strong>#{requestId}</strong>) was cancelled by the hospital.</p>
                                <p>No other matching requests were found nearby. However, your donation is still urgently needed!</p>
                                <p>Please <strong>continue to {encodedDestHospital}</strong> to make a <strong>general blood inventory donation</strong>. The hospital will add your blood directly to their stock to help future patients.</p>
                                {(mapsUrl is not null ? $"<p><a href='{mapsUrl}' style='background:#c92a2a;color:#fff;padding:10px 20px;border-radius:4px;text-decoration:none;'>Open Navigation</a></p>" : "")}
                                <p style='color:#495057;margin-top:20px;'>Your time and generosity save lives. Thank you!</p>
                                <p style='color:#868e96;font-size:12px;margin-top:30px;'>LifeLink Blood Donation Management System</p>
                            </div>";

                    backgroundEmailDispatcher.EnqueueEmail(donor.Email, emailSubject, emailHtml);
                }
                catch { /* Best-effort */ }
            }

            return new CancelRequestResponseDto(
                CancelledRequestId: requestId,
                CancellationReason: dto.CancellationReason,
                CancelledAt: now,
                RerouteScenario: rerouteScenario,
                ReroutedDonorId: donor?.Id,
                ReroutedDonorName: donor?.FullName,
                NewRequestId: newRequest?.Id,
                NewHospitalName: newHospital?.Name ?? newRequest?.HospitalName,
                Message: rerouteScenario switch
                {
                    "Rerouted" => $"Request #{requestId} cancelled. Donor {donor?.FullName} rerouted to request #{newRequest?.Id} at {(newHospital?.Name ?? newRequest?.HospitalName)}.",
                    "FallbackToInventory" => $"Request #{requestId} cancelled. Donor {donor?.FullName} directed to donate general blood inventory at {(originalHospital?.Name ?? request.HospitalName)}.",
                    _ => $"Request #{requestId} cancelled. No active donor was in-transit."
                }
            );
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    /// <summary>Haversine great-circle distance (km) between two decimal-degree coordinates.</summary>
    private static double CalculateDistance(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0)
              * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
