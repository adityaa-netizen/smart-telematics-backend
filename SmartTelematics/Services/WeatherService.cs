using SmartTelematics.Models;
using System.Text.Json;

namespace SmartTelematics.Services;

public class WeatherService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<WeatherService> _logger;

    // Simple cache to avoid hammering the API - cache per lat/lng rounded to 2 decimals
    private readonly Dictionary<string, (WeatherData data, DateTime fetchedAt)> _cache = new();
    private readonly TimeSpan _cacheDuration = TimeSpan.FromMinutes(10);

    public WeatherService(HttpClient httpClient, ILogger<WeatherService> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<WeatherData?> GetWeatherAsync(double lat, double lng)
    {
        // Round coordinates to reduce redundant API calls for nearby points
        var cacheKey = $"{Math.Round(lat, 2)},{Math.Round(lng, 2)}";

        if (_cache.TryGetValue(cacheKey, out var cached) &&
            DateTime.UtcNow - cached.fetchedAt < _cacheDuration)
        {
            return cached.data;
        }

        try
        {
            var url = $"https://api.open-meteo.com/v1/forecast" +
                      $"?latitude={lat}&longitude={lng}" +
                      $"&current=temperature_2m,wind_speed_10m,precipitation,weather_code" +
                      $"&timezone=auto";

            var response = await _httpClient.GetStringAsync(url);
            var json = JsonDocument.Parse(response);
            var current = json.RootElement.GetProperty("current");

            var weatherCode = current.GetProperty("weather_code").GetInt32();
            var temp = current.GetProperty("temperature_2m").GetDouble();
            var wind = current.GetProperty("wind_speed_10m").GetDouble();
            var precip = current.GetProperty("precipitation").GetDouble();

            var weather = new WeatherData
            {
                Lat = lat,
                Lng = lng,
                Temperature = temp,
                WindSpeed = wind,
                Precipitation = precip,
                WeatherCode = weatherCode,
                Description = GetWeatherDescription(weatherCode),
                IsExtreme = IsExtremeWeather(weatherCode, wind, precip, temp)
            };

            _cache[cacheKey] = (weather, DateTime.UtcNow);
            return weather;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch weather for {Lat},{Lng}", lat, lng);
            return null;
        }
    }

    // WMO Weather Codes: https://open-meteo.com/en/docs
    private static string GetWeatherDescription(int code) => code switch
    {
        0 => "Clear sky",
        1 or 2 or 3 => "Partly cloudy",
        45 or 48 => "Foggy",
        51 or 53 or 55 => "Drizzle",
        61 or 63 or 65 => "Rain",
        71 or 73 or 75 => "Snow",
        77 => "Snow grains",
        80 or 81 or 82 => "Heavy rain showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm with hail",
        _ => "Unknown"
    };

    private static bool IsExtremeWeather(int code, double wind, double precip, double temp) =>
        code >= 80 ||           // Heavy rain or worse
        wind > 60 ||            // High winds (>60 km/h)
        precip > 10 ||          // Heavy precipitation
        temp > 42 ||            // Extreme heat
        temp < -10;             // Extreme cold
}