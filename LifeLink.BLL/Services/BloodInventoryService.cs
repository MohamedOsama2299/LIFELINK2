using System.Data;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Business service implementing blood inventory management, stock level audits,
/// stock transfers between hospitals, and low-inventory alert monitoring.
/// Every stock mutation is recorded as a batch so that UnitsAvailable is always
/// derived from unexpired batch quantities.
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

        var stocks = await InventoryRepo.FindAsync(s => s.HospitalId == hospitalId, ct);
        return stocks.Select(s => ToDto(s, hospital.Name)).ToList();
    }

    public async Task<HospitalInventorySummaryDto> GetHospitalInventorySummaryAsync(int hospitalId, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var stocks = await InventoryRepo.FindAsync(s => s.HospitalId == hospitalId, ct);
        var dtos = stocks.Select(s => ToDto(s, hospital.Name)).ToList();

        return new HospitalInventorySummaryDto(
            HospitalId: hospitalId,
            HospitalName: hospital.Name,
            TotalUnitsAvailable: dtos.Sum(s => s.UnitsAvailable),
            LowStockAlertsCount: dtos.Count(s => s.UnitsAvailable < 5),
            Stocks: dtos);
    }

    public async Task<IReadOnlyList<BloodInventoryDto>> GetAllInventoriesAsync(
        string? bloodType = null,
        bool lowStockOnly = false,
        int threshold = 5,
        CancellationToken ct = default)
    {
        var normalizedType = string.IsNullOrWhiteSpace(bloodType) ? null : BloodTypes.Normalize(bloodType);
        var hospitals = (await HospitalRepo.GetAllAsync(ct)).ToDictionary(h => h.Id, h => h.Name);
        var all = await InventoryRepo.GetAllAsync(ct);

        var filtered = all.Where(s =>
            (string.IsNullOrWhiteSpace(normalizedType) || s.BloodType == normalizedType) &&
            (!lowStockOnly || s.UnitsAvailable < threshold));

        return filtered
            .Select(s => ToDto(s, hospitals.GetValueOrDefault(s.HospitalId) ?? "Unknown Hospital"))
            .ToList();
    }

    public async Task<BloodInventoryDto?> GetStockAsync(int hospitalId, string bloodType, CancellationToken ct = default)
    {
        var normalizedType = BloodTypes.Normalize(bloodType);
        var stock = await InventoryRepo.FirstOrDefaultAsync(s => s.HospitalId == hospitalId && s.BloodType == normalizedType, ct);
        if (stock is null)
        {
            return null;
        }

        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct);
        return ToDto(stock, hospital?.Name ?? "Unknown Hospital");
    }

    public Task<BloodInventoryDto> AddStockAsync(
        int hospitalId,
        string bloodType,
        int units,
        string? notes = null,
        CancellationToken ct = default) =>
        ExecuteInTransactionAsync(async token =>
        {
            var batch = await AddBatchCoreAsync(hospitalId, bloodType, units, null, null, notes, token);
            var stock = await SyncInventoryWithBatchesAsync(hospitalId, batch.BloodType, token);
            return await ToStockDtoAsync(stock, token);
        }, ct);

    public Task<BloodInventoryDto> DeductStockAsync(
        int hospitalId,
        string bloodType,
        int units,
        string? notes = null,
        CancellationToken ct = default) =>
        ExecuteInTransactionAsync(async token =>
        {
            var normalizedType = BloodTypes.Normalize(bloodType);
            await DeductFromBatchesAsync(hospitalId, normalizedType, units, notes, token);
            var stock = await SyncInventoryWithBatchesAsync(hospitalId, normalizedType, token);
            return await ToStockDtoAsync(stock, token);
        }, ct);

    public Task<BloodInventoryDto> SetStockAsync(
        int hospitalId,
        string bloodType,
        int units,
        string? notes = null,
        CancellationToken ct = default) =>
        ExecuteInTransactionAsync(async token =>
        {
            var normalizedType = BloodTypes.Normalize(bloodType);
            var current = await GetActiveBatchTotalAsync(hospitalId, normalizedType, token);

            if (units > current)
            {
                await AddBatchCoreAsync(hospitalId, normalizedType, units - current, null, null, notes, token);
            }
            else if (units < current)
            {
                await DeductFromBatchesAsync(hospitalId, normalizedType, current - units, notes, token);
            }

            var stock = await SyncInventoryWithBatchesAsync(hospitalId, normalizedType, token);
            return await ToStockDtoAsync(stock, token);
        }, ct);

    public Task<bool> TransferStockAsync(TransferStockDto dto, CancellationToken ct = default) =>
        ExecuteInTransactionAsync(async token =>
        {
            if (dto.FromHospitalId == dto.ToHospitalId)
            {
                throw new ArgumentException("Source and destination hospitals must be different.");
            }

            if (dto.Units <= 0)
            {
                throw new ArgumentException("Units to transfer must be greater than zero.");
            }

            var fromHospital = await HospitalRepo.GetByIdAsync(dto.FromHospitalId, token)
                ?? throw new KeyNotFoundException($"Source hospital with ID {dto.FromHospitalId} was not found.");
            var toHospital = await HospitalRepo.GetByIdAsync(dto.ToHospitalId, token)
                ?? throw new KeyNotFoundException($"Destination hospital with ID {dto.ToHospitalId} was not found.");

            var normalizedType = BloodTypes.Normalize(dto.BloodType);
            var now = DateTime.UtcNow;

            var sourceBatches = (await BatchRepo.FindAsync(
                    b => b.HospitalId == dto.FromHospitalId &&
                         b.BloodType == normalizedType &&
                         !b.IsExpired &&
                         b.ExpiresAtUtc > now &&
                         b.Units > 0,
                    token))
                .OrderBy(b => b.ExpiresAtUtc)
                .ToList();

            var available = sourceBatches.Sum(b => b.Units);
            if (available < dto.Units)
            {
                throw new ArgumentException(
                    $"Insufficient unexpired batch stock at source hospital. Requested {dto.Units} unit(s) but only {available} unit(s) are available.");
            }

            var remaining = dto.Units;
            foreach (var srcBatch in sourceBatches)
            {
                if (remaining <= 0) break;

                var take = Math.Min(srcBatch.Units, remaining);
                srcBatch.Units -= take;
                remaining -= take;
                BatchRepo.Update(srcBatch);

                var transferNote = string.IsNullOrWhiteSpace(dto.Notes)
                    ? $"Transferred from Hospital #{fromHospital.Id} ({fromHospital.Name}) [Source Batch #{srcBatch.Id}]"
                    : $"{dto.Notes} | Transferred from Hospital #{fromHospital.Id} ({fromHospital.Name}) [Source Batch #{srcBatch.Id}]";

                await BatchRepo.AddAsync(new BloodBatch
                {
                    HospitalId = toHospital.Id,
                    BloodType = normalizedType,
                    Units = take,
                    CollectedAtUtc = srcBatch.CollectedAtUtc,
                    ExpiresAtUtc = srcBatch.ExpiresAtUtc,
                    IsExpired = false,
                    Notes = transferNote
                }, token);
            }

            await unitOfWork.CompleteAsync(token);
            await SyncInventoryWithBatchesAsync(dto.FromHospitalId, normalizedType, token);
            await SyncInventoryWithBatchesAsync(dto.ToHospitalId, normalizedType, token);
            return true;
        }, ct);

    public async Task<IReadOnlyList<LowStockAlertDto>> GetLowStockAlertsAsync(
        int? hospitalId = null,
        int threshold = 5,
        CancellationToken ct = default)
    {
        var hospitals = (await HospitalRepo.GetAllAsync(ct)).ToDictionary(h => h.Id, h => h.Name);
        var stocks = await InventoryRepo.GetAllAsync(ct);

        return stocks
            .Where(s => (!hospitalId.HasValue || s.HospitalId == hospitalId.Value) && s.UnitsAvailable < threshold)
            .Select(s => new LowStockAlertDto(
                s.HospitalId,
                hospitals.GetValueOrDefault(s.HospitalId) ?? "Unknown Hospital",
                s.BloodType,
                s.UnitsAvailable,
                threshold,
                s.UnitsAvailable == 0 ? "Critical" : "Low"))
            .ToList();
    }

    public async Task<HospitalInventorySummaryDto> InitializeHospitalInventoryAsync(int hospitalId, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var existing = await InventoryRepo.FindAsync(s => s.HospitalId == hospitalId, ct);
        var existingTypes = existing.Select(s => s.BloodType).ToHashSet();

        var missing = BloodTypes.All
            .Where(bt => !existingTypes.Contains(BloodTypes.Normalize(bt)))
            .Select(bt => new BloodInventory
            {
                HospitalId = hospitalId,
                BloodType = BloodTypes.Normalize(bt),
                UnitsAvailable = 0,
                LastUpdated = DateTime.UtcNow
            })
            .ToList();

        if (missing.Count > 0)
        {
            await InventoryRepo.AddRangeAsync(missing, ct);
            await unitOfWork.CompleteAsync(ct);
            existing = await InventoryRepo.FindAsync(s => s.HospitalId == hospitalId, ct);
        }

        var dtos = existing.Select(s => ToDto(s, hospital.Name)).ToList();
        return new HospitalInventorySummaryDto(
            HospitalId: hospitalId,
            HospitalName: hospital.Name,
            TotalUnitsAvailable: dtos.Sum(s => s.UnitsAvailable),
            LowStockAlertsCount: dtos.Count(s => s.UnitsAvailable < 5),
            Stocks: dtos);
    }

    public Task<BloodBatchDto> AddBatchAsync(
        int hospitalId,
        string bloodType,
        int units,
        DateTime? collectedAtUtc = null,
        DateTime? expiresAtUtc = null,
        string? notes = null,
        CancellationToken ct = default) =>
        ExecuteInTransactionAsync(async token =>
        {
            var batch = await AddBatchCoreAsync(hospitalId, bloodType, units, collectedAtUtc, expiresAtUtc, notes, token);
            await SyncInventoryWithBatchesAsync(hospitalId, batch.BloodType, token);
            var hospital = await HospitalRepo.GetByIdAsync(hospitalId, token);
            return ToBatchDto(batch, hospital?.Name ?? "Unknown Hospital");
        }, ct);

    public async Task<IReadOnlyList<BloodBatchDto>> GetExpiringSoonAsync(
        int hospitalId,
        int days = 7,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var cutoff = now.AddDays(days);
        var batches = await BatchRepo.FindAsync(
            b => b.HospitalId == hospitalId && !b.IsExpired && b.ExpiresAtUtc > now && b.ExpiresAtUtc <= cutoff && b.Units > 0,
            ct);

        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct);
        return batches.OrderBy(b => b.ExpiresAtUtc).Select(b => ToBatchDto(b, hospital?.Name ?? "Unknown Hospital")).ToList();
    }

    public Task<int> RecalculateAvailableAsync(int hospitalId, string bloodType, CancellationToken ct = default) =>
        ExecuteInTransactionAsync(async token =>
        {
            var normalizedType = BloodTypes.Normalize(bloodType);
            var stock = await SyncInventoryWithBatchesAsync(hospitalId, normalizedType, token);
            return stock.UnitsAvailable;
        }, ct);

    public Task TryCreditVerifiedDonationAsync(
        int hospitalId,
        string bloodType,
        int unitsDonated,
        int donationId,
        CancellationToken ct = default) =>
        ExecuteInTransactionAsync(async token =>
        {
            var normalizedType = BloodTypes.Normalize(bloodType);
            var batch = await AddBatchCoreAsync(
                hospitalId,
                normalizedType,
                unitsDonated,
                null,
                null,
                $"Credited from verified donation #{donationId}.",
                token);
            await SyncInventoryWithBatchesAsync(hospitalId, batch.BloodType, token);
        }, ct);

    // ─────────────────────────────────────────────────────────────────────────
    //  Batch / inventory helpers
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<BloodBatch> AddBatchCoreAsync(
        int hospitalId,
        string bloodType,
        int units,
        DateTime? collectedAtUtc,
        DateTime? expiresAtUtc,
        string? notes,
        CancellationToken ct)
    {
        if (units <= 0)
        {
            throw new ArgumentException("Units must be greater than zero.", nameof(units));
        }

        var normalizedType = BloodTypes.Normalize(bloodType);
        if (!BloodTypes.IsValid(normalizedType))
        {
            throw new ArgumentException("Blood type must be a valid ABO/Rh blood group.", nameof(bloodType));
        }

        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        var now = DateTime.UtcNow;
        var collected = collectedAtUtc ?? now;
        var expires = expiresAtUtc ?? collected.AddDays(35);

        if (collected > now)
        {
            throw new ArgumentException("CollectedAtUtc cannot be in the future.", nameof(collectedAtUtc));
        }

        if (expires <= now)
        {
            throw new ArgumentException("ExpiresAtUtc must be in the future. Expired batches cannot be added to inventory.", nameof(expiresAtUtc));
        }

        if (expires <= collected)
        {
            throw new ArgumentException("ExpiresAtUtc must be greater than CollectedAtUtc.", nameof(expiresAtUtc));
        }

        var batch = new BloodBatch
        {
            HospitalId = hospital.Id,
            BloodType = normalizedType,
            Units = units,
            CollectedAtUtc = collected,
            ExpiresAtUtc = expires,
            IsExpired = false,
            Notes = notes
        };

        await BatchRepo.AddAsync(batch, ct);
        await unitOfWork.CompleteAsync(ct);
        return batch;
    }

    private async Task<int> DeductFromBatchesAsync(
        int hospitalId,
        string bloodType,
        int units,
        string? notes,
        CancellationToken ct)
    {
        if (units <= 0)
        {
            throw new ArgumentException("Units to deduct must be greater than zero.", nameof(units));
        }

        var now = DateTime.UtcNow;
        var batches = (await BatchRepo.FindAsync(
                b => b.HospitalId == hospitalId &&
                     b.BloodType == bloodType &&
                     !b.IsExpired &&
                     b.ExpiresAtUtc > now,
                ct))
            .OrderBy(b => b.ExpiresAtUtc)
            .ToList();

        var remaining = units;
        foreach (var batch in batches)
        {
            if (remaining <= 0)
            {
                break;
            }

            var consumed = Math.Min(batch.Units, remaining);
            batch.Units -= consumed;
            remaining -= consumed;

            batch.Notes = string.IsNullOrWhiteSpace(notes) ? batch.Notes : notes;
            BatchRepo.Update(batch);
        }

        if (remaining > 0)
        {
            var available = units - remaining;
            throw new ArgumentException(
                $"Insufficient unexpired batch stock. Requested {units} unit(s) but only {available} unit(s) are available for FIFO deduction.",
                nameof(units));
        }

        await unitOfWork.CompleteAsync(ct);
        return units;
    }

    private async Task<int> GetActiveBatchTotalAsync(int hospitalId, string bloodType, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var batches = await BatchRepo.FindAsync(
            b => b.HospitalId == hospitalId &&
                 b.BloodType == bloodType &&
                 !b.IsExpired &&
                 b.ExpiresAtUtc > now,
            ct);

        return batches.Sum(b => b.Units);
    }

    private async Task<BloodInventory> SyncInventoryWithBatchesAsync(int hospitalId, string bloodType, CancellationToken ct)
    {
        var total = await GetActiveBatchTotalAsync(hospitalId, bloodType, ct);
        var stock = await InventoryRepo.FirstOrDefaultAsync(s => s.HospitalId == hospitalId && s.BloodType == bloodType, ct);

        if (stock is null)
        {
            stock = new BloodInventory
            {
                HospitalId = hospitalId,
                BloodType = bloodType,
                UnitsAvailable = total,
                LastUpdated = DateTime.UtcNow
            };
            await InventoryRepo.AddAsync(stock, ct);
        }
        else if (stock.UnitsAvailable != total)
        {
            stock.UnitsAvailable = total;
            stock.LastUpdated = DateTime.UtcNow;
            InventoryRepo.Update(stock);
        }

        await unitOfWork.CompleteAsync(ct);
        return stock;
    }

    private async Task<BloodInventoryDto> ToStockDtoAsync(BloodInventory stock, CancellationToken ct)
    {
        var hospital = await HospitalRepo.GetByIdAsync(stock.HospitalId, ct);
        return ToDto(stock, hospital?.Name ?? "Unknown Hospital");
    }

    private async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken ct)
    {
        var ownsTransaction = !unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        }

        try
        {
            var result = await operation(ct);
            if (ownsTransaction)
            {
                await unitOfWork.CommitTransactionAsync(ct);
            }

            return result;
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

    private async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct) =>
        await ExecuteInTransactionAsync(async token =>
        {
            await operation(token);
            return true;
        }, ct);

    private static BloodInventoryDto ToDto(BloodInventory stock, string hospitalName) =>
        new(
            stock.Id,
            stock.HospitalId,
            hospitalName,
            stock.BloodType,
            stock.UnitsAvailable,
            stock.UnitsAvailable switch
            {
                0 => "Critical",
                < 5 => "Low",
                _ => "Sufficient"
            },
            stock.LastUpdated);

    private static BloodBatchDto ToBatchDto(BloodBatch batch, string hospitalName) =>
        new(
            batch.Id,
            batch.HospitalId,
            hospitalName,
            batch.BloodType,
            batch.Units,
            batch.CollectedAtUtc,
            batch.ExpiresAtUtc,
            batch.ExpiresAtUtc <= DateTime.UtcNow || batch.IsExpired,
            batch.Notes);
}
