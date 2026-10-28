using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Enums;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service managing hospital blood stocks with enum-based blood groups,
/// stock level adjustments, summaries, and low-inventory alerts.
/// </summary>
public class BloodStockService(IUnitOfWork unitOfWork) : IBloodStockService
{
    private IGenericRepository<BloodStock> StockRepo => unitOfWork.Repository<BloodStock>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();

    public async Task<IReadOnlyList<BloodStockDto>> GetStockByHospitalAsync(int hospitalId, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var existingStocks = await StockRepo.FindAsync(s => s.HospitalId == hospitalId, ct);
        var stockMap = existingStocks.ToDictionary(s => s.BloodType);

        var result = new List<BloodStockDto>();

        foreach (BloodGroup group in Enum.GetValues<BloodGroup>())
        {
            if (stockMap.TryGetValue(group, out var stock))
            {
                result.Add(new BloodStockDto(
                    Id: stock.Id,
                    HospitalId: hospital.Id,
                    HospitalName: hospital.Name,
                    BloodType: stock.BloodType,
                    BloodTypeDisplay: stock.BloodType.ToDisplayString(),
                    QuantityUnits: stock.QuantityUnits,
                    LastUpdatedAt: stock.LastUpdatedAt,
                    Status: DetermineStatus(stock.QuantityUnits)
                ));
            }
            else
            {
                // Unregistered groups represented with 0 available units
                result.Add(new BloodStockDto(
                    Id: 0,
                    HospitalId: hospital.Id,
                    HospitalName: hospital.Name,
                    BloodType: group,
                    BloodTypeDisplay: group.ToDisplayString(),
                    QuantityUnits: 0,
                    LastUpdatedAt: DateTime.UtcNow,
                    Status: DetermineStatus(0)
                ));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<BloodStockSummaryDto>> GetOverallStockSummaryAsync(CancellationToken ct = default)
    {
        var allStocks = await StockRepo.GetAllAsync(ct);

        var grouped = allStocks
            .GroupBy(s => s.BloodType)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    TotalUnits = g.Sum(x => x.QuantityUnits),
                    HospitalsCount = g.Count(x => x.QuantityUnits > 0)
                });

        var result = new List<BloodStockSummaryDto>();

        foreach (BloodGroup group in Enum.GetValues<BloodGroup>())
        {
            if (grouped.TryGetValue(group, out var summary))
            {
                result.Add(new BloodStockSummaryDto(
                    BloodType: group,
                    BloodTypeDisplay: group.ToDisplayString(),
                    TotalQuantityUnits: summary.TotalUnits,
                    HospitalsWithStockCount: summary.HospitalsCount,
                    Status: DetermineStatus(summary.TotalUnits)
                ));
            }
            else
            {
                result.Add(new BloodStockSummaryDto(
                    BloodType: group,
                    BloodTypeDisplay: group.ToDisplayString(),
                    TotalQuantityUnits: 0,
                    HospitalsWithStockCount: 0,
                    Status: "Critical"
                ));
            }
        }

        return result;
    }

    public async Task<BloodStockDto> UpdateStockUnitsAsync(UpdateBloodStockDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var bloodGroup = BloodGroupExtensions.ParseBloodGroup(dto.BloodType);

        var hospital = await HospitalRepo.GetByIdAsync(dto.HospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {dto.HospitalId} was not found.");

        var stock = await StockRepo.FirstOrDefaultAsync(
            s => s.HospitalId == dto.HospitalId && s.BloodType == bloodGroup, ct);

        var op = dto.Operation?.Trim().ToLowerInvariant() ?? "set";

        if (stock is null)
        {
            var initialQuantity = op switch
            {
                "deduct" => throw new InvalidOperationException($"Cannot deduct units from non-existent stock of {bloodGroup.ToDisplayString()}."),
                _ => dto.QuantityUnits
            };

            stock = new BloodStock
            {
                HospitalId = dto.HospitalId,
                BloodType = bloodGroup,
                QuantityUnits = initialQuantity,
                LastUpdatedAt = DateTime.UtcNow
            };

            await StockRepo.AddAsync(stock, ct);
        }
        else
        {
            switch (op)
            {
                case "add":
                    stock.QuantityUnits += dto.QuantityUnits;
                    break;

                case "deduct":
                    if (stock.QuantityUnits < dto.QuantityUnits)
                    {
                        throw new InvalidOperationException(
                            $"Insufficient stock for blood type {bloodGroup.ToDisplayString()} at {hospital.Name}. Available: {stock.QuantityUnits}, Requested deduction: {dto.QuantityUnits}.");
                    }
                    stock.QuantityUnits -= dto.QuantityUnits;
                    break;

                case "set":
                default:
                    stock.QuantityUnits = dto.QuantityUnits;
                    break;
            }

            stock.LastUpdatedAt = DateTime.UtcNow;
            StockRepo.Update(stock);
        }

        await unitOfWork.CompleteAsync(ct);

        return new BloodStockDto(
            Id: stock.Id,
            HospitalId: hospital.Id,
            HospitalName: hospital.Name,
            BloodType: stock.BloodType,
            BloodTypeDisplay: stock.BloodType.ToDisplayString(),
            QuantityUnits: stock.QuantityUnits,
            LastUpdatedAt: stock.LastUpdatedAt,
            Status: DetermineStatus(stock.QuantityUnits)
        );
    }

    public async Task<IReadOnlyList<LowBloodStockAlertDto>> GetLowStockAlertsAsync(int threshold = 5, CancellationToken ct = default)
    {
        var hospitals = (await HospitalRepo.GetAllAsync(ct)).ToDictionary(h => h.Id, h => h.Name);
        var lowStocks = await StockRepo.FindAsync(s => s.QuantityUnits < threshold, ct);

        return lowStocks
            .Select(s => new LowBloodStockAlertDto(
                HospitalId: s.HospitalId,
                HospitalName: hospitals.GetValueOrDefault(s.HospitalId, "Unknown Hospital"),
                BloodType: s.BloodType,
                BloodTypeDisplay: s.BloodType.ToDisplayString(),
                QuantityUnits: s.QuantityUnits,
                Threshold: threshold,
                AlertSeverity: s.QuantityUnits <= 2 ? "Critical" : "Warning"
            ))
            .OrderBy(a => a.QuantityUnits)
            .ToList();
    }

    private static string DetermineStatus(int units) =>
        units switch
        {
            <= 2 => "Critical",
            <= 5 => "Low",
            _ => "Sufficient"
        };
}
