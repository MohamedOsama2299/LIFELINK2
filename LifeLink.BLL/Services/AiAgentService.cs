using System.Data;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Implementation of the AI Agent integration service.
/// </summary>
public class AiAgentService(
    IUnitOfWork unitOfWork,
    ILocationService locationService,
    IEligibilityService eligibilityService) : IAiAgentService
{
    // Radius cap for nearby-hospital searches (km)
    private const double DefaultRadiusKm = 50.0;

    // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    //  GET /api/ai-agent/hospitals
    // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    /// <inheritdoc />
    public async Task<IReadOnlyList<NearestHospitalResultDto>> GetNearestHospitalsAsync(
        NearestHospitalQueryDto query,
        CancellationToken ct = default)
    {
        var hospitalRepo    = unitOfWork.Repository<Hospital>();
        var inventoryRepo   = unitOfWork.Repository<BloodInventory>();
        var slotRepo        = unitOfWork.Repository<AppointmentSlot>();

        var hospitals  = await hospitalRepo.GetAllAsync(ct);
        var inventories = await inventoryRepo.FindAsync(
            bi => bi.BloodType == query.BloodType && bi.UnitsAvailable > 0,
            ct);
        var inventoryByHospital = inventories
            .GroupBy(bi => bi.HospitalId)
            .ToDictionary(g => g.Key, g => g.First());

        // Only hospitals that actually hold the requested blood type
        var eligible = hospitals
            .Where(h => inventoryByHospital.ContainsKey(h.Id))
            .Select(h => new
            {
                Hospital  = h,
                Inventory = inventoryByHospital[h.Id],
                Distance  = locationService.CalculateDistanceInKm(
                                query.Latitude, query.Longitude,
                                h.Latitude, h.Longitude)
            })
            .Where(x => x.Distance <= DefaultRadiusKm)
            .OrderBy(x => x.Distance)
            .ToList();

        // Pull available (unbooked) future slots in one query and group by hospital
        var now      = DateTime.UtcNow;
        var allSlots = await slotRepo.FindAsync(
            s => !s.IsBooked && s.SlotStartUtc > now,
            ct);
        var slotsByHospital = allSlots
            .GroupBy(s => s.HospitalId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var results = eligible.Select(x =>
        {
            var slots = slotsByHospital.TryGetValue(x.Hospital.Id, out var list)
                ? list
                    .OrderBy(s => s.SlotStartUtc)
                    .Select(s => new AvailableSlotDto(s.Id, s.SlotStartUtc, s.SlotEndUtc))
                    .ToList()
                : [];

            return new NearestHospitalResultDto(
                HospitalId:       x.Hospital.Id,
                Name:             x.Hospital.Name,
                Address:          x.Hospital.Address,
                PhoneNumber:      x.Hospital.PhoneNumber,
                Latitude:         x.Hospital.Latitude,
                Longitude:        x.Hospital.Longitude,
                DistanceKm:       Math.Round(x.Distance, 2),
                UnitsAvailable:   x.Inventory.UnitsAvailable,
                AvailableSlots:   slots
            );
        }).ToList();

        return results;
    }

    // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    //  POST /api/ai-agent/book-appointment
    // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    /// <inheritdoc />
    public Task<BookAppointmentResultDto> BookAppointmentAsync(
        BookAppointmentDto dto,
        CancellationToken ct = default) =>
        BookAppointmentAsync(dto, callerUserId: null, ct);

    /// <inheritdoc />
    public async Task<BookAppointmentResultDto> BookAppointmentAsync(
        BookAppointmentDto dto,
        int? callerUserId,
        CancellationToken ct = default)
    {
        var hospitalRepo = unitOfWork.Repository<Hospital>();
        var slotRepo     = unitOfWork.Repository<AppointmentSlot>();

        // Validate donor eligibility when authenticated
        if (callerUserId.HasValue)
        {
            var eligibility = await eligibilityService.GetEligibilityDetailsAsync(callerUserId.Value, ct);
            if (!eligibility.IsEligible)
            {
                throw new InvalidOperationException(eligibility.ReasonMessage);
            }
        }

        // Validate hospital existence
        var hospital = await hospitalRepo.GetByIdAsync(dto.HospitalId, ct)
            ?? throw new KeyNotFoundException(
                $"Hospital with ID {dto.HospitalId} was not found.");

        // Begin exclusive transaction to prevent concurrent double bookings
        await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            // Re-read slot inside the transaction for a consistent, locked view
            var slot = await slotRepo.GetByIdAsync(dto.SlotId, ct)
                ?? throw new KeyNotFoundException(
                    $"Appointment slot with ID {dto.SlotId} was not found.");

            if (slot.HospitalId != dto.HospitalId)
            {
                throw new InvalidOperationException(
                    $"Slot {dto.SlotId} does not belong to hospital {dto.HospitalId}.");
            }

            if (slot.IsBooked)
            {
                throw new ConflictException(
                    $"Appointment slot {dto.SlotId} has already been booked. Please choose another slot.");
            }

            if (slot.SlotStartUtc <= DateTime.UtcNow)
            {
                throw new InvalidOperationException(
                    $"Appointment slot {dto.SlotId} is in the past and can no longer be booked.");
            }

            if (callerUserId.HasValue)
            {
                var nowUtc = DateTime.UtcNow;
                var existingBookings = await slotRepo.FindAsync(
                    s => s.IsBooked &&
                         s.DonorUserId == callerUserId.Value &&
                         s.SlotEndUtc > nowUtc,
                    ct);
                if (existingBookings.Any())
                {
                    throw new ConflictException("You already have an active future appointment booking.");
                }
            }

            // Commit the booking
            slot.IsBooked     = true;
            slot.DonorUserId  = callerUserId;
            slot.DonorName    = dto.DonorName.Trim();
            slot.DonorPhone   = dto.DonorPhone.Trim();
            slot.BookedAtUtc  = DateTime.UtcNow;
            slotRepo.Update(slot);

            await unitOfWork.CompleteAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);

            return new BookAppointmentResultDto(
                AppointmentSlotId: slot.Id,
                HospitalId:        hospital.Id,
                HospitalName:      hospital.Name,
                DonorName:         slot.DonorName,
                DonorPhone:        slot.DonorPhone,
                SlotStartUtc:      slot.SlotStartUtc,
                SlotEndUtc:        slot.SlotEndUtc,
                BookedAtUtc:       slot.BookedAtUtc!.Value
            );
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    //  POST /api/ai-agent/emergency-inventory
    // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    /// <inheritdoc />
    public async Task<EmergencyInventoryResultDto> CheckEmergencyInventoryAsync(
        EmergencyInventoryQueryDto query,
        CancellationToken ct = default)
    {
        var hospitalRepo  = unitOfWork.Repository<Hospital>();
        var inventoryRepo = unitOfWork.Repository<BloodInventory>();

        var hospitals = await hospitalRepo.GetAllAsync(ct);
        var inventories = await inventoryRepo.FindAsync(
            bi => bi.BloodType == query.BloodType && bi.UnitsAvailable > 0,
            ct);

        var inventoryByHospital = inventories
            .GroupBy(bi => bi.HospitalId)
            .ToDictionary(g => g.Key, g => g.First());
        var hospitalLookup      = hospitals.ToDictionary(h => h.Id);

        var nearbyItems = inventories
            .Where(bi => hospitalLookup.ContainsKey(bi.HospitalId))
            .Select(bi =>
            {
                var h       = hospitalLookup[bi.HospitalId];
                var distKm  = locationService.CalculateDistanceInKm(
                                  query.Latitude, query.Longitude,
                                  h.Latitude, h.Longitude);
                return new
                {
                    Hospital    = h,
                    Inventory   = bi,
                    DistanceKm  = distKm
                };
            })
            .Where(x => x.DistanceKm <= DefaultRadiusKm)
            .OrderBy(x => x.DistanceKm)
            .ToList();

        var items = nearbyItems.Select(x => new EmergencyInventoryItemDto(
            HospitalId:         x.Hospital.Id,
            HospitalName:       x.Hospital.Name,
            Address:            x.Hospital.Address,
            PhoneNumber:        x.Hospital.PhoneNumber,
            DistanceKm:         Math.Round(x.DistanceKm, 2),
            UnitsAvailable:     x.Inventory.UnitsAvailable,
            CanFulfillRequest:  x.Inventory.UnitsAvailable >= query.RequestedBags
        )).ToList();

        return new EmergencyInventoryResultDto(
            BloodType:                      query.BloodType,
            RequestedBags:                  query.RequestedBags,
            TotalUnitsAvailableNearby:      items.Sum(i => i.UnitsAvailable),
            CanFulfillFromSingleHospital:   items.Any(i => i.CanFulfillRequest),
            NearbyHospitals:                items
        );
    }
}
