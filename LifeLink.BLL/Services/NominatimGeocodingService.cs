using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LifeLink.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace LifeLink.BLL.Services;

/// <summary>
/// Geocoding service backed by OpenStreetMap Nominatim.
/// </summary>
public class NominatimGeocodingService(
    HttpClient httpClient,
    ILogger<NominatimGeocodingService> logger) : IGeocodingService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<(double? Latitude, double? Longitude)> GeocodeAsync(
        string? address,
        string? city,
        CancellationToken ct = default)
    {
        var trimmedAddress = address?.Trim();
        var trimmedCity = city?.Trim();

        if (string.IsNullOrWhiteSpace(trimmedAddress) && string.IsNullOrWhiteSpace(trimmedCity))
        {
            return (null, null);
        }

        try
        {
            if (!httpClient.DefaultRequestHeaders.UserAgent.Any())
            {
                httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("LifeLinkApp/1.0");
            }

            // 1. Try "{address}, {city}, Egypt" (or "{address}, Egypt" if city is empty)
            if (!string.IsNullOrWhiteSpace(trimmedAddress))
            {
                var primaryQuery = string.IsNullOrWhiteSpace(trimmedCity)
                    ? $"{trimmedAddress}, Egypt"
                    : $"{trimmedAddress}, {trimmedCity}, Egypt";

                var primaryResult = await QueryNominatimAsync(primaryQuery, ct);
                if (primaryResult.Latitude.HasValue && primaryResult.Longitude.HasValue)
                {
                    return primaryResult;
                }
            }

            // 2. Fallback to "{city}, Egypt"
            if (!string.IsNullOrWhiteSpace(trimmedCity))
            {
                var fallbackQuery = $"{trimmedCity}, Egypt";
                return await QueryNominatimAsync(fallbackQuery, ct);
            }

            return (null, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Nominatim geocoding failed for Address='{Address}', City='{City}'.", trimmedAddress, trimmedCity);
            return (null, null);
        }
    }

    private async Task<(double? Latitude, double? Longitude)> QueryNominatimAsync(string query, CancellationToken ct)
    {
        var encodedQuery = Uri.EscapeDataString(query);
        var url = $"https://nominatim.openstreetmap.org/search?q={encodedQuery}&format=json&limit=1";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("LifeLinkApp/1.0");

        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Nominatim returned status {StatusCode} for query '{Query}'.", (int)response.StatusCode, query);
            return (null, null);
        }

        var json = await response.Content.ReadAsStringAsync(ct);
        var results = JsonSerializer.Deserialize<List<NominatimResult>>(json, JsonOptions);
        var first = results?.FirstOrDefault();

        if (first is null)
        {
            return (null, null);
        }

        if (double.TryParse(first.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
            double.TryParse(first.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            return (lat, lon);
        }

        return (null, null);
    }

    private sealed class NominatimResult
    {
        [JsonPropertyName("lat")]
        public string? Lat { get; set; }

        [JsonPropertyName("lon")]
        public string? Lon { get; set; }
    }
}
