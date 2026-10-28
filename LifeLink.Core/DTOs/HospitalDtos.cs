namespace LifeLink.Core.DTOs;

public record CreateHospitalDto(
    string Name,
    string Address,
    string PhoneNumber,
    double Latitude,
    double Longitude,
    string? Email = null
);

public record HospitalResponseDto(
    int Id,
    string Name,
    string Address,
    string PhoneNumber,
    double Latitude,
    double Longitude,
    DateTime CreatedAt
);

public record NearbyHospitalDto(
    int Id,
    string Name,
    string Address,
    string PhoneNumber,
    double Latitude,
    double Longitude,
    double DistanceKm,
    DateTime CreatedAt
);
