using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service contract for managing hospital blood stock levels, transactions, and low stock monitoring.
/// </summary>
public interface IBloodInventoryService
{
    /// <summary>
    /// Retrieves all stock records for a specific hospital across all blood types.
    /// </summary>
    Task<IReadOnlyList<BloodInventoryDto>> GetHospitalInventoryAsync(int hospitalId, CancellationToken ct = default);

    /// <summary>
    /// Retrieves full summary of inventory for a specific hospital.
    /// </summary>
    Task<HospitalInventorySummaryDto> GetHospitalInventorySummaryAsync(int hospitalId, CancellationToken ct = default);

    /// <summary>
    /// Retrieves blood stocks across all hospitals, with optional filtering by blood type and low stock status.
    /// </summary>
    Task<IReadOnlyList<BloodInventoryDto>> GetAllInventoriesAsync(string? bloodType = null, bool lowStockOnly = false, int threshold = 5, CancellationToken ct = default);

    /// <summary>
    /// Retrieves stock for a specific blood type at a specific hospital.
    /// </summary>
    Task<BloodInventoryDto?> GetStockAsync(int hospitalId, string bloodType, CancellationToken ct = default);

    /// <summary>
    /// Increments the available stock units for a specific blood type at a hospital.
    /// </summary>
    Task<BloodInventoryDto> AddStockAsync(int hospitalId, string bloodType, int units, string? notes = null, CancellationToken ct = default);

    /// <summary>
    /// Decrements the available stock units for a specific blood type at a hospital, ensuring units do not go below zero.
    /// </summary>
    Task<BloodInventoryDto> DeductStockAsync(int hospitalId, string bloodType, int units, string? notes = null, CancellationToken ct = default);

    /// <summary>
    /// Overwrites/sets the absolute available stock units for a specific blood type at a hospital.
    /// </summary>
    Task<BloodInventoryDto> SetStockAsync(int hospitalId, string bloodType, int units, string? notes = null, CancellationToken ct = default);

    /// <summary>
    /// Transfers blood units from one hospital's stock to another in a single atomic transaction.
    /// </summary>
    Task<bool> TransferStockAsync(TransferStockDto dto, CancellationToken ct = default);

    /// <summary>
    /// Retrieves active low-stock alerts across all hospitals or for a specific hospital.
    /// </summary>
    Task<IReadOnlyList<LowStockAlertDto>> GetLowStockAlertsAsync(int? hospitalId = null, int threshold = 5, CancellationToken ct = default);

    /// <summary>
    /// Initializes missing standard 8 blood types with 0 units for a hospital.
    /// </summary>
    Task<HospitalInventorySummaryDto> InitializeHospitalInventoryAsync(int hospitalId, CancellationToken ct = default);

    /// <summary>
    /// Adds a blood batch with collection and expiration dates (defaulting to collectedAtUtc + 35 days).
    /// </summary>
    Task<BloodBatchDto> AddBatchAsync(
        int hospitalId,
        string bloodType,
        int units,
        DateTime? collectedAtUtc = null,
        DateTime? expiresAtUtc = null,
        string? notes = null,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves non-expired batches for a hospital expiring within the specified number of days.
    /// </summary>
    Task<IReadOnlyList<BloodBatchDto>> GetExpiringSoonAsync(int hospitalId, int days = 7, CancellationToken ct = default);

    /// <summary>
    /// Recalculates BloodInventory.UnitsAvailable from non-expired batches for a hospital and blood type.
    /// </summary>
    Task<int> RecalculateAvailableAsync(int hospitalId, string bloodType, CancellationToken ct = default);

    /// <summary>
    /// Best-effort credits a hospital's blood inventory from a verified donation.
    /// </summary>
    Task TryCreditVerifiedDonationAsync(int hospitalId, string bloodType, int unitsDonated, int donationId, CancellationToken ct = default);
}
