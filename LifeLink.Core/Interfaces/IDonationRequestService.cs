using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for managing blood donation request lifecycles.
/// </summary>
public interface IDonationRequestService
{
    /// <summary>
    /// Atomically validates donor eligibility, RBC compatibility, and request availability,
    /// then creates a <see cref="BloodDonation"/> and transitions the request to Accepted.
    /// </summary>
    Task<BloodDonation> CreateAcceptedDonationAsync(
        int donorUserId,
        int donationRequestId,
        string initialDonationStatus,
        int unitsDonated,
        string? notes,
        CancellationToken ct = default);

    /// <summary>
    /// Completes an accepted or in-transit donation request inside a database transaction:
    /// - Updates request status to Completed and records CompletedAt
    /// - Updates donor's LastDonationDate (triggering the 90-day cooldown)
    /// - Increases hospital's blood stock / inventory by the donated quantity
    /// - Sends notification to donor via SignalR and Email
    /// </summary>
    Task<CompleteDonationResponseDto> CompleteDonationAsync(
        int requestId,
        CompleteDonationDto dto,
        int? callerHospitalId,
        bool isAdmin,
        CancellationToken ct = default);

    /// <summary>
    /// Cancels a donation request (Hospital/Admin only) and handles any in-transit donor:
    /// - Scenario A: Donor is in-transit → search for a nearby matching request and reroute automatically.
    /// - Scenario B: No matching request found → direct donor to the original hospital for a general inventory donation.
    /// Runs all database mutations inside a single atomic transaction.
    /// </summary>
    Task<CancelRequestResponseDto> CancelRequestAsync(
        int requestId,
        CancelRequestDto dto,
        int? callerHospitalId,
        bool isAdmin,
        CancellationToken ct = default);
}
