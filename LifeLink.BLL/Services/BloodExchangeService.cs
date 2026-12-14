using System.Data;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service responsible for handling replacement blood donations / exchanges at hospitals.
/// </summary>
public class BloodExchangeService(IUnitOfWork unitOfWork, IEligibilityService eligibilityService) : IBloodExchangeService
{
    private const int MinimumDonationIntervalDays = 90;

    public async Task<BloodExchangeResponseDto> ProcessBloodExchangeAsync(
        int hospitalId,
        CreateBloodExchangeDto dto,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!BloodTypes.IsValid(dto.RequestedBloodType) || !BloodTypes.IsValid(dto.ReplacementBloodType))
        {
            throw new ArgumentException("Requested and replacement blood types must be valid ABO/Rh blood groups.");
        }

        var requestedBloodType = BloodTypes.Normalize(dto.RequestedBloodType);
        var replacementBloodType = BloodTypes.Normalize(dto.ReplacementBloodType);

        // 1. Verify hospital existence
        var hospitalRepo = unitOfWork.Repository<Hospital>();
        var hospital = await hospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        // 2. Look up donor by National ID if registered on LifeLink platform
        var userRepo = unitOfWork.Repository<User>();
        var donorUser = !string.IsNullOrWhiteSpace(dto.DonorNationalId)
            ? await userRepo.FirstOrDefaultAsync(u => u.NationalId == dto.DonorNationalId.Trim(), ct)
            : null;

        // Check IsActive, MedicalHistory, and 90-day cooldown eligibility if donor is registered
        if (donorUser is not null)
        {
            var eligibility = await eligibilityService.GetEligibilityDetailsAsync(donorUser.Id, ct);
            if (!eligibility.IsEligible)
            {
                throw new InvalidOperationException(
                    $"Donor with National ID {dto.DonorNationalId} is currently not eligible to donate. " +
                    eligibility.ReasonMessage);
            }
        }

        // 3. Execute atomic blood exchange inside a serializable database transaction
        var ownsTransaction = !unitOfWork.HasActiveTransaction;
        if (ownsTransaction)
        {
            await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        }

        try
        {
            var inventoryRepo = unitOfWork.Repository<BloodInventory>();
            var batchRepo = unitOfWork.Repository<BloodBatch>();
            var now = DateTime.UtcNow;

            // a. Check requested blood type stock from unexpired batches and deduct FIFO
            var activeReqBatches = (await batchRepo.FindAsync(
                    b => b.HospitalId == hospitalId &&
                         b.BloodType == requestedBloodType &&
                         !b.IsExpired &&
                         b.ExpiresAtUtc > now &&
                         b.Units > 0,
                    ct))
                .OrderBy(b => b.ExpiresAtUtc)
                .ToList();

            var availableUnits = activeReqBatches.Sum(b => b.Units);
            if (availableUnits < dto.RequestedUnits)
            {
                throw new InvalidOperationException(
                    $"Insufficient stock for blood type '{requestedBloodType}'. " +
                    $"Requested: {dto.RequestedUnits} units, Available: {availableUnits} units.");
            }

            var remainingToDeduct = dto.RequestedUnits;
            foreach (var batch in activeReqBatches)
            {
                if (remainingToDeduct <= 0) break;
                var take = Math.Min(batch.Units, remainingToDeduct);
                batch.Units -= take;
                remainingToDeduct -= take;
                if (batch.Units == 0)
                {
                    batch.IsExpired = true;
                }

                batchRepo.Update(batch);
            }

            if (remainingToDeduct != 0)
            {
                throw new InvalidOperationException(
                    "FIFO deduction could not consume the requested units from active blood batches.");
            }

            async Task SyncStockFromBatchesAsync(string bloodType, CancellationToken token)
            {
                var total = (await batchRepo.FindAsync(
                        b => b.HospitalId == hospitalId &&
                             b.BloodType == bloodType &&
                             !b.IsExpired &&
                             b.ExpiresAtUtc > now &&
                             b.Units > 0,
                        token))
                    .Sum(b => b.Units);

                var stock = await inventoryRepo.FirstOrDefaultAsync(
                    bi => bi.HospitalId == hospitalId && bi.BloodType == bloodType, token);

                if (stock is null)
                {
                    await inventoryRepo.AddAsync(new BloodInventory
                    {
                        HospitalId = hospitalId,
                        BloodType = bloodType,
                        UnitsAvailable = total,
                        LastUpdated = DateTime.UtcNow
                    }, token);
                }
                else if (stock.UnitsAvailable != total)
                {
                    stock.UnitsAvailable = total;
                    stock.LastUpdated = DateTime.UtcNow;
                    inventoryRepo.Update(stock);
                }
            }

            await SyncStockFromBatchesAsync(requestedBloodType, ct);

            // b. Record the replacement donation as a future-dated batch, then derive stock from batches
            await batchRepo.AddAsync(new BloodBatch
            {
                HospitalId = hospitalId,
                BloodType = replacementBloodType,
                Units = dto.ReplacementUnits,
                CollectedAtUtc = now,
                ExpiresAtUtc = now.AddDays(35),
                IsExpired = false,
                Notes = $"Blood exchange replacement by {dto.DonorName}"
            }, ct);

            await unitOfWork.CompleteAsync(ct);
            await SyncStockFromBatchesAsync(replacementBloodType, ct);

            // c. Update donor's LastDonationDate if registered
            if (donorUser is not null)
            {
                donorUser.LastDonationDate = DateTime.UtcNow;
                userRepo.Update(donorUser);
            }

            // d. Persist audit transaction
            var exchangeTransaction = new BloodExchangeTransaction
            {
                HospitalId = hospitalId,
                RequestedBloodType = dto.RequestedBloodType,
                RequestedUnits = dto.RequestedUnits,
                ReplacementBloodType = dto.ReplacementBloodType,
                ReplacementUnits = dto.ReplacementUnits,
                DonorName = dto.DonorName,
                DonorNationalId = dto.DonorNationalId,
                DonorPhone = dto.DonorPhone,
                DonorUserId = donorUser?.Id,
                Notes = dto.Notes,
                ProcessedAtUtc = DateTime.UtcNow
            };

            var transactionRepo = unitOfWork.Repository<BloodExchangeTransaction>();
            await transactionRepo.AddAsync(exchangeTransaction, ct);

            await unitOfWork.CompleteAsync(ct);
            if (ownsTransaction)
            {
                await unitOfWork.CommitTransactionAsync(ct);
            }

            return new BloodExchangeResponseDto(
                TransactionId: exchangeTransaction.Id,
                HospitalId: hospitalId,
                IssuedBloodType: exchangeTransaction.RequestedBloodType,
                IssuedUnits: exchangeTransaction.RequestedUnits,
                ReceivedBloodType: exchangeTransaction.ReplacementBloodType,
                ReceivedUnits: exchangeTransaction.ReplacementUnits,
                ProcessedAtUtc: exchangeTransaction.ProcessedAtUtc,
                DonorName: exchangeTransaction.DonorName,
                DonorNationalId: exchangeTransaction.DonorNationalId,
                Notes: exchangeTransaction.Notes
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
}
