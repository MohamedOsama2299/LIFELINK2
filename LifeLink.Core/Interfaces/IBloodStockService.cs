using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for BloodStock inventory management per hospital.
/// </summary>
public interface IBloodStockService
{
    /// <summary>
    /// Retrieves current blood stock levels for a specific hospital across all blood types.
    /// </summary>
    Task<IReadOnlyList<BloodStockDto>> GetStockByHospitalAsync(int hospitalId, CancellationToken ct = default);

    /// <summary>
    /// Retrieves overall stock aggregate grouped by blood type across all registered hospitals.
    /// </summary>
    Task<IReadOnlyList<BloodStockSummaryDto>> GetOverallStockSummaryAsync(CancellationToken ct = default);

    /// <summary>
    /// Updates or adds units for a hospital's blood stock.
    /// </summary>
    Task<BloodStockDto> UpdateStockUnitsAsync(UpdateBloodStockDto dto, CancellationToken ct = default);

    /// <summary>
    /// Lists all blood stocks falling below the specified threshold (&lt; 5 units by default).
    /// </summary>
    Task<IReadOnlyList<LowBloodStockAlertDto>> GetLowStockAlertsAsync(int threshold = 5, CancellationToken ct = default);
}
