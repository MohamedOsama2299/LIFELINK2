namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service for resolving street addresses and cities into geographic coordinates.
/// </summary>
public interface IGeocodingService
{
    Task<(double? Latitude, double? Longitude)> GeocodeAsync(
        string? address,
        string? city,
        CancellationToken ct = default);
}
