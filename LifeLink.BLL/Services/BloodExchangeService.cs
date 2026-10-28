using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service responsible for handling replacement blood donations / exchanges at hospitals.
/// </summary>
public class BloodExchangeService(IUnitOfWork unitOfWork) : IBloodExchangeService
{
    private const int MinimumDonationIntervalDays = 90;

    public async Task<BloodExchangeResponseDto> ProcessBloodExchangeAsync(
        int hospitalId,
        CreateBloodExchangeDto dto,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        // 1. Verify hospital existence
        var hospitalRepo = unitOfWork.Repository<Hospital>();
        var hospital = await hospitalRepo.GetByIdAsync(hospitalId, ct)
            ?? throw new KeyNotFoundException($"Hospital with ID {hospitalId} was not found.");

        // 2. Look up donor by National ID if registered on LifeLink platform
        var userRepo = unitOfWork.Repository<User>();
        var donorUser = await userRepo.FirstOrDefaultAsync(u => u.NationalId == dto.DonorNationalId, ct);

        // Check 90-day cooldown eligibility if donor is registered
        if (donorUser?.LastDonationDate is not null)
        {
            var daysSinceDonation = (DateTime.UtcNow - donorUser.LastDonationDate.Value).TotalDays;
            if (daysSinceDonation < MinimumDonationIntervalDays)
            {
                var remainingDays = (int)Math.Ceiling(MinimumDonationIntervalDays - daysSinceDonation);
                var nextEligibleDate = donorUser.LastDonationDate.Value.AddDays(MinimumDonationIntervalDays);
                throw new InvalidOperationException(
                    $"Donor with National ID {dto.DonorNationalId} is currently not eligible to donate. " +
                    $"Cooldown period of {MinimumDonationIntervalDays} days is active ({remainingDays} days remaining, next eligible on {nextEligibleDate:yyyy-MM-dd}).");
            }
        }

        // 3. Execute atomic blood exchange inside database transaction
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var inventoryRepo = unitOfWork.Repository<BloodInventory>();

            // a. Check requested blood type stock
            var requestedStock = await inventoryRepo.FirstOrDefaultAsync(
                bi => bi.HospitalId == hospitalId && bi.BloodType == dto.RequestedBloodType, ct)
                ?? throw new InvalidOperationException(
                    $"Hospital '{hospital.Name}' currently has no stock recorded for requested blood type '{dto.RequestedBloodType}'.");

            if (requestedStock.UnitsAvailable < dto.RequestedUnits)
            {
                throw new InvalidOperationException(
                    $"Insufficient stock for blood type '{dto.RequestedBloodType}'. " +
                    $"Requested: {dto.RequestedUnits} units, Available: {requestedStock.UnitsAvailable} units.");
            }

            // Deduct requested units
            requestedStock.UnitsAvailable -= dto.RequestedUnits;
            requestedStock.LastUpdated = DateTime.UtcNow;
            inventoryRepo.Update(requestedStock);

            // b. Upsert replacement blood type stock
            var replacementStock = await inventoryRepo.FirstOrDefaultAsync(
                bi => bi.HospitalId == hospitalId && bi.BloodType == dto.ReplacementBloodType, ct);

            if (replacementStock is not null)
            {
                replacementStock.UnitsAvailable += dto.ReplacementUnits;
                replacementStock.LastUpdated = DateTime.UtcNow;
                inventoryRepo.Update(replacementStock);
            }
            else
            {
                var newStock = new BloodInventory
                {
                    HospitalId = hospitalId,
                    BloodType = dto.ReplacementBloodType,
                    UnitsAvailable = dto.ReplacementUnits,
                    LastUpdated = DateTime.UtcNow
                };
                await inventoryRepo.AddAsync(newStock, ct);
            }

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
            await unitOfWork.CommitTransactionAsync(ct);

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
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }
}

