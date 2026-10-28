namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for geographical and spatial distance calculations.
/// </summary>
public interface ILocationService
{
    /// <summary>
    /// Calculates the great-circle distance between two geographical points using the Haversine formula.
    /// </summary>
    /// <param name="lat1">Latitude of the first point in decimal degrees.</param>
    /// <param name="lon1">Longitude of the first point in decimal degrees.</param>
    /// <param name="lat2">Latitude of the second point in decimal degrees.</param>
    /// <param name="lon2">Longitude of the second point in decimal degrees.</param>
    /// <returns>The distance in kilometers (km).</returns>
    double CalculateDistanceInKm(double lat1, double lon1, double lat2, double lon2);

    /// <summary>
    /// Calculates distance accepting decimal coordinates.
    /// </summary>
    double CalculateDistanceInKm(decimal lat1, decimal lon1, decimal lat2, decimal lon2);

    /// <summary>
    /// Persists the donor's current GPS location coordinates to the database.
    /// </summary>
    /// <param name="donorId">Donor user identifier.</param>
    /// <param name="latitude">Current latitude in decimal degrees.</param>
    /// <param name="longitude">Current longitude in decimal degrees.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if the donor was found and updated; otherwise false.</returns>
    Task<bool> UpdateDonorLocationAsync(int donorId, decimal latitude, decimal longitude, CancellationToken ct = default);

    /// <summary>
    /// Persists the donor's current GPS location coordinates to the database (double overload).
    /// </summary>
    Task<bool> UpdateDonorLocationAsync(int donorId, double latitude, double longitude, CancellationToken ct = default);
}
