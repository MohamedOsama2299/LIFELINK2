using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service contract for the AI Agent integration module.
/// Covers nearest-hospital lookup, transactional slot booking, and emergency inventory checks.
/// </summary>
public interface IAiAgentService
{
    /// <summary>
    /// Identifies the nearest hospitals that hold the requested blood type,
    /// ordered by distance, together with their available appointment slots.
    /// </summary>
    Task<IReadOnlyList<NearestHospitalResultDto>> GetNearestHospitalsAsync(
        NearestHospitalQueryDto query,
        CancellationToken ct = default);

    /// <summary>
    /// Commits a specific appointment slot inside an exclusive database transaction
    /// to prevent double booking under concurrent requests.
    /// Throws <see cref="KeyNotFoundException"/> if the hospital or slot does not exist.
    /// Throws <see cref="InvalidOperationException"/> if the slot is already taken.
    /// </summary>
    Task<BookAppointmentResultDto> BookAppointmentAsync(
        BookAppointmentDto dto,
        CancellationToken ct = default);

    Task<BookAppointmentResultDto> BookAppointmentAsync(
        BookAppointmentDto dto,
        int? callerUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Queries active <see cref="Core.Entities.BloodInventory"/> records for hospitals
    /// near the caller's location that carry the required blood type and volume.
    /// </summary>
    Task<EmergencyInventoryResultDto> CheckEmergencyInventoryAsync(
        EmergencyInventoryQueryDto query,
        CancellationToken ct = default);
}
