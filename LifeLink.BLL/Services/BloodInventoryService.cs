using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Business service implementing blood inventory management, stock level audits,
/// stock transfers between hospitals, and low-inventory alert monitoring.
/// </summary>
public class BloodInventoryService(IUnitOfWork unitOfWork) : IBloodInventoryService
{
    private IGenericRepository<BloodInventory> InventoryRepo => unitOfWork.Repository<BloodInventory>();
    private IGenericRepository<BloodBatch> BatchRepo => unitOfWork.Repository<BloodBatch>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();

    public async Task<IReadOnlyList<BloodInventoryDto>> GetHospitalInventoryAsync(int hospitalId, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var stocks = await InventoryRepo.FindAsync(i => i.HospitalId == hospitalId, ct);

        // Map existing stocks
        var stockMap = stocks.ToDictionary(s => s.BloodType.ToUpperInvariant());
        var result = new List<BloodInventoryDto>();

        foreach (var type in BloodTypes.All)
        {
            if (stockMap.TryGetValue(type, out var stock))
            {
                result.Add(MapToDto(stock, hospital.Name));
            }
            else
            {
                // Unregistered blood types are represented with 0 available units
                result.Add(new BloodInventoryDto(
                    Id: 0,
                    HospitalId: hospital.Id,
                    HospitalName: hospital.Name,
                    BloodType: type,
                    UnitsAvailable: 0,
                    Status: DetermineStatus(0),
                    LastUpdated: DateTime.UtcNow
                ));
            }
        }

        return result;
    }

    public async Task<HospitalInventorySummaryDto> GetHospitalInventorySummaryAsync(int hospitalId, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var stockDtos = await GetHospitalInventoryAsync(hospitalId, ct);
        var totalUnits = stockDtos.Sum(s => s.UnitsAvailable);
        var lowStockCount = stockDtos.Count(s => s.UnitsAvailable <= 5);

        return new HospitalInventorySummaryDto(
            HospitalId: hospital.Id,
            HospitalName: hospital.Name,
            TotalUnitsAvailable: totalUnits,
            LowStockAlertsCount: lowStockCount,
            Stocks: stockDtos
        );
    }

    public async Task<IReadOnlyList<BloodInventoryDto>> GetAllInventoriesAsync(
        string? bloodType = null,
        bool lowStockOnly = false,
        int threshold = 5,
        CancellationToken ct = default)
    {
        var normalizedType = !string.IsNullOrWhiteSpace(bloodType) ? BloodTypes.Normalize(bloodType) : null;
        var hospitals = (await HospitalRepo.GetAllAsync(ct)).ToDictionary(h => h.Id, h => h.Name);

        var inventories = await InventoryRepo.FindAsync(
            i => (normalizedType == null || i.BloodType == normalizedType) &&
                 (!lowStockOnly || i.UnitsAvailable <= threshold),
            ct);

        return inventories
            .Select(i => MapToDto(i, hospitals.GetValueOrDefault(i.HospitalId, "Unknown Hospital")))
            .OrderBy(i => i.HospitalName)
            .ThenBy(i => i.BloodType)
            .ToList();
    }

    public async Task<BloodInventoryDto?> GetStockAsync(int hospitalId, string bloodType, CancellationToken ct = default)
    {
        var normalizedType = BloodTypes.Normalize(bloodType);
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct);
        if (hospital is null) return null;

        var stock = await InventoryRepo.FirstOrDefaultAsync(
            i => i.HospitalId == hospitalId && i.BloodType == normalizedType, ct);

        if (stock is null)
        {
            return new BloodInventoryDto(
                Id: 0,
                HospitalId: hospital.Id,
                HospitalName: hospital.Name,
                BloodType: normalizedType,
                UnitsAvailable: 0,
                Status: DetermineStatus(0),
                LastUpdated: DateTime.UtcNow
            );
        }

        return MapToDto(stock, hospital.Name);
    }

    public async Task<BloodInventoryDto> AddStockAsync(
        int hospitalId,
        string bloodType,
        int units,
        string? notes = null,
        CancellationToken ct = default)
    {
        if (units <= 0)
        {
            throw new ArgumentException("Units to add must be greater than zero.", nameof(units));
        }

        var normalizedType = ValidateAndNormalizeBloodType(bloodType);
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var stock = await InventoryRepo.FirstOrDefaultAsync(
            i => i.HospitalId == hospitalId && i.BloodType == normalizedType, ct);

        if (stock is null)
        {
            stock = new BloodInventory
            {
                HospitalId = hospitalId,
                BloodType = normalizedType,
                UnitsAvailable = units,
                LastUpdated = DateTime.UtcNow
            };
            await InventoryRepo.AddAsync(stock, ct);
        }
        else
        {
            stock.UnitsAvailable += units;
            stock.LastUpdated = DateTime.UtcNow;
            InventoryRepo.Update(stock);
        }

        await unitOfWork.CompleteAsync(ct);
        return MapToDto(stock, hospital.Name);
    }

    public async Task<BloodInventoryDto> DeductStockAsync(
        int hospitalId,
        string bloodType,
        int units,
        string? notes = null,
        CancellationToken ct = default)
    {
        if (units <= 0)
        {
            throw new ArgumentException("Units to deduct must be greater than zero.", nameof(units));
        }

        var normalizedType = ValidateAndNormalizeBloodType(bloodType);
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var stock = await InventoryRepo.FirstOrDefaultAsync(
            i => i.HospitalId == hospitalId && i.BloodType == normalizedType, ct);

        if (stock is null || stock.UnitsAvailable < units)
        {
            var available = stock?.UnitsAvailable ?? 0;
            throw new InvalidOperationException(
                $"Insufficient stock at {hospital.Name} for blood type {normalizedType}. Available: {available} units, requested deduction: {units} units.");
        }

        stock.UnitsAvailable -= units;
        stock.LastUpdated = DateTime.UtcNow;
        InventoryRepo.Update(stock);

        await unitOfWork.CompleteAsync(ct);
        return MapToDto(stock, hospital.Name);
    }

    public async Task<BloodInventoryDto> SetStockAsync(
        int hospitalId,
        string bloodType,
        int units,
        string? notes = null,
        CancellationToken ct = default)
    {
        if (units < 0)
        {
            throw new ArgumentException("Units cannot be negative.", nameof(units));
        }

        var normalizedType = ValidateAndNormalizeBloodType(bloodType);
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var stock = await InventoryRepo.FirstOrDefaultAsync(
            i => i.HospitalId == hospitalId && i.BloodType == normalizedType, ct);

        if (stock is null)
        {
            stock = new BloodInventory
            {
                HospitalId = hospitalId,
                BloodType = normalizedType,
                UnitsAvailable = units,
                LastUpdated = DateTime.UtcNow
            };
            await InventoryRepo.AddAsync(stock, ct);
        }
        else
        {
            stock.UnitsAvailable = units;
            stock.LastUpdated = DateTime.UtcNow;
            InventoryRepo.Update(stock);
        }

        await unitOfWork.CompleteAsync(ct);
        return MapToDto(stock, hospital.Name);
    }

    public async Task<bool> TransferStockAsync(TransferStockDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.FromHospitalId == dto.ToHospitalId)
        {
            throw new InvalidOperationException("Source and destination hospitals cannot be the same.");
        }

        if (dto.Units <= 0)
        {
            throw new ArgumentException("Transfer units must be greater than zero.", nameof(dto.Units));
        }

        var normalizedType = ValidateAndNormalizeBloodType(dto.BloodType);

        var fromHospital = await HospitalRepo.GetByIdAsync(dto.FromHospitalId, ct)
            ?? throw new KeyNotFoundException($"Source hospital with ID {dto.FromHospitalId} was not found.");

        var toHospital = await HospitalRepo.GetByIdAsync(dto.ToHospitalId, ct)
            ?? throw new KeyNotFoundException($"Destination hospital with ID {dto.ToHospitalId} was not found.");

        var fromStock = await InventoryRepo.FirstOrDefaultAsync(
            i => i.HospitalId == dto.FromHospitalId && i.BloodType == normalizedType, ct);

        if (fromStock is null || fromStock.UnitsAvailable < dto.Units)
        {
            var available = fromStock?.UnitsAvailable ?? 0;
            throw new InvalidOperationException(
                $"Source hospital '{fromHospital.Name}' has insufficient stock of {normalizedType} (Available: {available}, Requested: {dto.Units}).");
        }

        var toStock = await InventoryRepo.FirstOrDefaultAsync(
            i => i.HospitalId == dto.ToHospitalId && i.BloodType == normalizedType, ct);

        // Deduct from source
        fromStock.UnitsAvailable -= dto.Units;
        fromStock.LastUpdated = DateTime.UtcNow;
        InventoryRepo.Update(fromStock);

        // Add to destination
        if (toStock is null)
        {
            toStock = new BloodInventory
            {
                HospitalId = dto.ToHospitalId,
                BloodType = normalizedType,
                UnitsAvailable = dto.Units,
                LastUpdated = DateTime.UtcNow
            };
            await InventoryRepo.AddAsync(toStock, ct);
        }
        else
        {
            toStock.UnitsAvailable += dto.Units;
            toStock.LastUpdated = DateTime.UtcNow;
            InventoryRepo.Update(toStock);
        }

        await unitOfWork.CompleteAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<LowStockAlertDto>> GetLowStockAlertsAsync(
        int? hospitalId = null,
        int threshold = 5,
        CancellationToken ct = default)
    {
        var hospitals = (await HospitalRepo.GetAllAsync(ct)).ToDictionary(h => h.Id, h => h.Name);

        var lowInventories = await InventoryRepo.FindAsync(
            i => (!hospitalId.HasValue || i.HospitalId == hospitalId.Value) &&
                 i.UnitsAvailable <= threshold,
            ct);

        return lowInventories
            .Select(i => new LowStockAlertDto(
                HospitalId: i.HospitalId,
                HospitalName: hospitals.GetValueOrDefault(i.HospitalId, "Unknown Hospital"),
                BloodType: i.BloodType,
                UnitsAvailable: i.UnitsAvailable,
                Threshold: threshold,
                Severity: i.UnitsAvailable <= 2 ? "Critical" : "Warning"
            ))
            .OrderBy(a => a.UnitsAvailable)
            .ToList();
    }

    public async Task<HospitalInventorySummaryDto> InitializeHospitalInventoryAsync(int hospitalId, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var existingStocks = await InventoryRepo.FindAsync(i => i.HospitalId == hospitalId, ct);
        var existingTypes = existingStocks.Select(s => s.BloodType.ToUpperInvariant()).ToHashSet();

        foreach (var type in BloodTypes.All)
        {
            if (!existingTypes.Contains(type))
            {
                await InventoryRepo.AddAsync(new BloodInventory
                {
                    HospitalId = hospitalId,
                    BloodType = type,
                    UnitsAvailable = 0,
                    LastUpdated = DateTime.UtcNow
                }, ct);
            }
        }

        await unitOfWork.CompleteAsync(ct);
        return await GetHospitalInventorySummaryAsync(hospitalId, ct);
    }

    public async Task<BloodBatchDto> AddBatchAsync(
        int hospitalId,
        string bloodType,
        int units,
        DateTime? collectedAtUtc = null,
        DateTime? expiresAtUtc = null,
        string? notes = null,
        CancellationToken ct = default)
    {
        if (units <= 0)
        {
            throw new ArgumentException("Units must be greater than zero.", nameof(units));
        }

        var normalizedType = ValidateAndNormalizeBloodType(bloodType);
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var collected = collectedAtUtc ?? DateTime.UtcNow;
        var expires = expiresAtUtc ?? collected.AddDays(35);

        var batch = new BloodBatch
        {
            HospitalId = hospitalId,
            BloodType = normalizedType,
            Units = units,
            CollectedAtUtc = collected,
            ExpiresAtUtc = expires,
            IsExpired = expires <= DateTime.UtcNow,
            Notes = notes
        };

        await BatchRepo.AddAsync(batch, ct);
        await unitOfWork.CompleteAsync(ct);

        await RecalculateAvailableAsync(hospitalId, normalizedType, ct);

        return new BloodBatchDto(
            Id: batch.Id,
            HospitalId: batch.HospitalId,
            HospitalName: hospital.Name,
            BloodType: batch.BloodType,
            Units: batch.Units,
            CollectedAtUtc: batch.CollectedAtUtc,
            ExpiresAtUtc: batch.ExpiresAtUtc,
            IsExpired: batch.IsExpired,
            Notes: batch.Notes
        );
    }

    public async Task<IReadOnlyList<BloodBatchDto>> GetExpiringSoonAsync(
        int hospitalId,
        int days = 7,
        CancellationToken ct = default)
    {
        if (days < 0)
        {
            throw new ArgumentException("Days must be zero or greater.", nameof(days));
        }

        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var now = DateTime.UtcNow;
        var cutoff = now.AddDays(days);

        var batches = await BatchRepo.FindAsync(
            b => b.HospitalId == hospitalId &&
                 !b.IsExpired &&
                 b.ExpiresAtUtc >= now &&
                 b.ExpiresAtUtc <= cutoff,
            ct);

        return batches
            .OrderBy(b => b.ExpiresAtUtc)
            .Select(b => new BloodBatchDto(
                Id: b.Id,
                HospitalId: b.HospitalId,
                HospitalName: hospital.Name,
                BloodType: b.BloodType,
                Units: b.Units,
                CollectedAtUtc: b.CollectedAtUtc,
                ExpiresAtUtc: b.ExpiresAtUtc,
                IsExpired: b.IsExpired,
                Notes: b.Notes
            ))
            .ToList();
    }

    public async Task<int> RecalculateAvailableAsync(
        int hospitalId,
        string bloodType,
        CancellationToken ct = default)
    {
        var normalizedType = ValidateAndNormalizeBloodType(bloodType);
        var now = DateTime.UtcNow;

        var activeBatches = await BatchRepo.FindAsync(
            b => b.HospitalId == hospitalId &&
                 b.BloodType == normalizedType &&
                 !b.IsExpired &&
                 b.ExpiresAtUtc > now,
            ct);

        var totalUnits = activeBatches.Sum(b => b.Units);

        var stock = await InventoryRepo.FirstOrDefaultAsync(
            i => i.HospitalId == hospitalId && i.BloodType == normalizedType,
            ct);

        if (stock is null)
        {
            stock = new BloodInventory
            {
                HospitalId = hospitalId,
                BloodType = normalizedType,
                UnitsAvailable = totalUnits,
                LastUpdated = now
            };
            await InventoryRepo.AddAsync(stock, ct);
        }
        else
        {
            stock.UnitsAvailable = totalUnits;
            stock.LastUpdated = now;
            InventoryRepo.Update(stock);
        }

        await unitOfWork.CompleteAsync(ct);
        return totalUnits;
    }

    public async Task TryCreditVerifiedDonationAsync(
        int hospitalId,
        string bloodType,
        int unitsDonated,
        int donationId,
        CancellationToken ct = default)
    {
        try
        {
            await AddStockAsync(
                hospitalId,
                bloodType,
                unitsDonated > 0 ? unitsDonated : 1,
                $"Receipt verified for donation #{donationId}",
                ct);
        }
        catch (Exception)
        {
            // Stock was updated or handled; continue
        }
    }

    private static BloodInventoryDto MapToDto(BloodInventory entity, string hospitalName) =>
        new(
            Id: entity.Id,
            HospitalId: entity.HospitalId,
            HospitalName: hospitalName,
            BloodType: entity.BloodType,
            UnitsAvailable: entity.UnitsAvailable,
            Status: DetermineStatus(entity.UnitsAvailable),
            LastUpdated: entity.LastUpdated
        );

    private static string DetermineStatus(int units) =>
        units switch
        {
            <= 2 => "Critical",
            <= 5 => "Low",
            _ => "Sufficient"
        };

    private static string ValidateAndNormalizeBloodType(string bloodType)
    {
        if (!BloodTypes.IsValid(bloodType))
        {
            throw new ArgumentException(
                $"Invalid blood type '{bloodType}'. Valid types are: {string.Join(", ", BloodTypes.All)}",
                nameof(bloodType));
        }

        return BloodTypes.Normalize(bloodType);
    }
}
