using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Implements geolocation calculations using the Haversine formula and donor location persistence.
/// </summary>
public class LocationService(IUnitOfWork unitOfWork) : ILocationService
{
    private const double EarthRadiusKm = 6371.0;

    /// <inheritdoc />
    public double CalculateDistanceInKm(double lat1, double lon1, double lat2, double lon2)
    {
        // Convert degrees to radians
        var dLat = ToRadians(lat2 - lat1);
        var dLon = ToRadians(lon2 - lon1);

        var rLat1 = ToRadians(lat1);
        var rLat2 = ToRadians(lat2);

        // Haversine formula
        var a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                Math.Cos(rLat1) * Math.Cos(rLat2) *
                Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0);

        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));

        var distance = EarthRadiusKm * c;

        // Round to 2 decimal places for clean reporting
        return Math.Round(distance, 2);
    }

    /// <inheritdoc />
    public double CalculateDistanceInKm(decimal lat1, decimal lon1, decimal lat2, decimal lon2)
    {
        return CalculateDistanceInKm((double)lat1, (double)lon1, (double)lat2, (double)lon2);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateDonorLocationAsync(int donorId, decimal latitude, decimal longitude, CancellationToken ct = default)
    {
        var userRepo = unitOfWork.Repository<User>();
        var user = await userRepo.GetByIdAsync(donorId, ct);
        if (user is null)
        {
            return false;
        }

        user.Latitude = latitude;
        user.Longitude = longitude;
        userRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);
        return true;
    }

    /// <inheritdoc />
    public Task<bool> UpdateDonorLocationAsync(int donorId, double latitude, double longitude, CancellationToken ct = default)
    {
        return UpdateDonorLocationAsync(donorId, (decimal)latitude, (decimal)longitude, ct);
    }

    private static double ToRadians(double degrees) => degrees * (Math.PI / 180.0);
}
