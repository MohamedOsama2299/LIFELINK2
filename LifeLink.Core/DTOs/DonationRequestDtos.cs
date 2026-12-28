using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace LifeLink.Core.DTOs;

/// <summary>
/// Payload for creating a new donation request.
/// Set IsExchange = true for direct hospital blood-bank exchange requests.
/// </summary>
public record CreateDonationRequestDto(
    [property: JsonIgnore] int UserId,
    string PatientName,
    [Required, StringLength(5)] string BloodTypeRequired,
    string UrgencyLevel,
    [Range(-90.0, 90.0)] decimal Latitude,
    [Range(-180.0, 180.0)] decimal Longitude,
    int? HospitalId = null,
    bool IsExchange = false,
    DateTime? ExpiresAt = null,
    [Range(1, 10)] int UnitsNeeded = 1,
    [StringLength(500)] string? Notes = null,
    string? Address = null,
    string? HospitalName = null,
    string? ContactPhone = null
);

/// <summary>
/// Response shape returned after creating or querying a donation request.
/// </summary>
public record DonationRequestResponseDto(
    int Id,
    int UserId,
    string PatientName,
    string BloodTypeRequired,
    int? HospitalId,
    string UrgencyLevel,
    bool IsFulfilled,
    bool IsExchange,
    bool IsCancelled,
    decimal Latitude,
    decimal Longitude,
    DateTime CreatedAt,
    DateTime? ExpiresAt = null,
    string Status = "Pending",
    int UnitsNeeded = 1,
    string? Notes = null
);

public record VerifyQrRequestDto(
    [Required, StringLength(100, MinimumLength = 4)] string QrToken,
    [Range(1, 10)] int? UnitsDonated = null,
    [StringLength(500)] string? Notes = null
);

public record VerifyQrResultDto(
    int RequestId,
    string Status,
    bool IsFulfilled,
    DateTime VerifiedAtUtc,
    string Message
);

/// <summary>
/// Response shape for the GET /nearby endpoint, includes computed distance.
/// Only non-exchange, non-cancelled, unfulfilled requests appear here.
/// </summary>
public record NearbyDonationRequestDto(
    int Id,
    string PatientName,
    string BloodTypeRequired,
    string UrgencyLevel,
    string? HospitalName,
    string Address,
    decimal Latitude,
    decimal Longitude,
    double DistanceKm,
    int? UserId = null,
    int? HospitalId = null,
    bool IsFulfilled = false,
    bool IsExchange = false,
    bool IsCancelled = false,
    DateTime? CreatedAt = null
);

/// <summary>
/// Response returned to donors whose linked request has been cancelled.
/// Donors can choose to proceed with a general hospital donation or cancel.
/// </summary>
public record CancelledRequestDonorNoticeDto(
    int DonationId,
    int DonorId,
    int CancelledRequestId,
    string Message,
    string DonationStatus
);

/// <summary>
/// Payload for an authenticated donor responding to a donation request (Accept or Reject).
/// </summary>
public record DonorResponseRequestDto
{
    /// <summary>
    /// Response action: "Accept" or "Reject" (case-insensitive).
    /// </summary>
    public string? Response { get; init; }

    /// <summary>
    /// Boolean flag alternative: true for Accept, false for Reject.
    /// </summary>
    public bool? IsAccepted { get; init; }

    /// <summary>
    /// Optional notes or comments from the donor (e.g. arrival time, reason for decline).
    /// </summary>
    public string? Notes { get; init; }

    public DonorResponseRequestDto() { }

    public DonorResponseRequestDto(string response, string? notes = null)
    {
        Response = response;
        Notes = notes;
    }

    public DonorResponseRequestDto(bool isAccepted, string? notes = null)
    {
        IsAccepted = isAccepted;
        Response = isAccepted ? "Accept" : "Reject";
        Notes = notes;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Accepts
    {
        get
        {
            if (IsAccepted.HasValue) return IsAccepted.Value;
            if (!string.IsNullOrWhiteSpace(Response))
            {
                var r = Response.Trim().ToLowerInvariant();
                return r is "accept" or "accepted" or "true" or "yes" or "1";
            }
            return false;
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Rejects
    {
        get
        {
            if (IsAccepted.HasValue) return !IsAccepted.Value;
            if (!string.IsNullOrWhiteSpace(Response))
            {
                var r = Response.Trim().ToLowerInvariant();
                return r is "reject" or "rejected" or "decline" or "declined" or "false" or "no" or "0";
            }
            return false;
        }
    }
}

/// <summary>
/// Response shape returned after a donor responds to a donation request.
/// </summary>
public record DonorResponseResultDto(
    int RequestId,
    int DonorId,
    string Status,
    string Message,
    int? ScheduledDonationId = null,
    DateTime RespondedAt = default,
    DonationRequestResponseDto? Request = null
);

/// <summary>
/// Payload sent by an accepting donor to update or trigger live GPS location sharing for hospital navigation.
/// </summary>
public record DonorLiveLocationUpdateDto(
    decimal? Latitude = null,
    decimal? Longitude = null,
    double? Heading = null,
    double? SpeedKmh = null,
    bool IsSharingActive = true,
    string? Notes = null
);

/// <summary>
/// Destination hospital or medical facility details for navigation.
/// </summary>
public record DestinationHospitalDto(
    int? HospitalId,
    string Name,
    string Address,
    string? PhoneNumber,
    decimal Latitude,
    decimal Longitude
);

/// <summary>
/// Real-time live navigation response returned to the donor and broadcast to requesters/staff.
/// </summary>
public record LiveLocationNavigationDto(
    int RequestId,
    int DonationId,
    int DonorId,
    string DonorName,
    string DonorBloodType,
    bool IsSharingActive,
    decimal DonorLatitude,
    decimal DonorLongitude,
    double? Heading,
    double? SpeedKmh,
    DestinationHospitalDto Destination,
    double DistanceKm,
    int EstimatedTravelMinutes,
    string GoogleMapsUrl,
    string AppleMapsUrl,
    string GeoUri,
    DateTime SharedAtUtc,
    string StatusMessage
);

/// <summary>
/// Payload for completing a donation request, verifying units donated and updating hospital inventory.
/// </summary>
public record CompleteDonationDto(
    [System.ComponentModel.DataAnnotations.Range(1, 10, ErrorMessage = "Units donated must be between 1 and 10.")]
    int UnitsDonated = 1,
    string? Notes = null
);

/// <summary>
/// Response payload returned after successfully completing a donation request.
/// </summary>
public record CompleteDonationResponseDto(
    int RequestId,
    string Status,
    DateTime CompletedAt,
    int DonorId,
    string DonorName,
    string BloodType,
    int UnitsDonated,
    int HospitalId,
    string HospitalName,
    int UpdatedHospitalStockUnits,
    string Message
);

/// <summary>
/// Payload for canceling a donation request. Hospital/Admin only.
/// </summary>
public record CancelRequestDto(
    [System.ComponentModel.DataAnnotations.Required(AllowEmptyStrings = false, ErrorMessage = "A cancellation reason is required.")]
    [System.ComponentModel.DataAnnotations.StringLength(500, MinimumLength = 5)]
    string CancellationReason = "Cancelled by hospital staff."
);

/// <summary>
/// Notification payload sent to a donor when they are rerouted to a new request
/// or directed to continue to the hospital as a general inventory donor.
/// </summary>
public record RerouteNotificationDto(
    int OriginalRequestId,
    int? NewRequestId,
    string Scenario,           // "Rerouted" | "FallbackToInventory"
    string Message,
    string? NewHospitalName,
    decimal? NewLatitude,
    decimal? NewLongitude,
    string? NewHospitalAddress,
    string? GoogleMapsUrl,
    DateTime NotifiedAtUtc
);

/// <summary>
/// Full response from a Hospital/Admin request cancellation, including reroute outcome.
/// </summary>
public record CancelRequestResponseDto(
    int CancelledRequestId,
    string CancellationReason,
    DateTime CancelledAt,
    string RerouteScenario,           // "Rerouted" | "FallbackToInventory" | "NoActiveDonor"
    int? ReroutedDonorId,
    string? ReroutedDonorName,
    int? NewRequestId,
    string? NewHospitalName,
    string Message
);
