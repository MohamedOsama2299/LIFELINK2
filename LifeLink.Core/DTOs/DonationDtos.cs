using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace LifeLink.Core.DTOs;

public record CreateDonationDto(
    int DonationRequestId,
    [property: JsonIgnore] int DonorId = 0,
    string? Notes = null,
    // TODO: Confirm max donation units with domain/medical lead
    [Range(1, 10)] int UnitsDonated = 1
);

public record DonationResponseDto(
    int Id,
    int DonationRequestId,
    int DonorId,
    DateTime DonationDate,
    string? Notes,
    string? BloodType = null,
    string Status = "Completed",
    bool IsVerifiedByHospital = false,
    DateTime? VerifiedAt = null,
    int? VerifiedByHospitalId = null,
    string? PublicCode = null
);

/// <summary>
/// Allows an affected donor to proceed with a general hospital donation
/// after their original linked request has been cancelled.
/// DonationRequestId is intentionally absent — this records a standalone donation.
/// </summary>
public record ProceedWithGeneralDonationDto(
    string? Notes = null,
    // TODO: Confirm max donation units with domain/medical lead
    [Range(1, 10)] int UnitsDonated = 1,
    int? HospitalId = null
);
