using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

public record CreateAppointmentSlotItemDto(
    [Required] DateTime SlotStartUtc,
    [Required] DateTime SlotEndUtc
);

public record CreateAppointmentSlotsDto(
    [Required] [MinLength(1)] IReadOnlyList<CreateAppointmentSlotItemDto> Slots,
    int? HospitalId = null
);

public record UpdateAppointmentSlotDto(
    [Required] DateTime SlotStartUtc,
    [Required] DateTime SlotEndUtc
);

public record BookAppointmentSlotDto(
    string? DonorName = null,
    string? DonorPhone = null
);

public record ConfirmSlotArrivalDto(
    string? BloodType = null,
    int UnitsDonated = 1,
    string? Notes = null
);

public record AppointmentSlotDto(
    int Id,
    int HospitalId,
    string HospitalName,
    DateTime SlotStartUtc,
    DateTime SlotEndUtc,
    bool IsBooked,
    int? DonorUserId,
    string? DonorName,
    string? DonorPhone,
    DateTime? BookedAtUtc
);
