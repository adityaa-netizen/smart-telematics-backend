using SmartTelematics.Data;
using SmartTelematics.Models;

namespace SmartTelematics.Services;

public class AlertEngine
{
    private readonly InMemoryStore _store;
    private readonly WeatherService _weatherService;
    private readonly ILogger<AlertEngine> _logger;

    // Track which alerts were recently sent to avoid spam (truckId + alertType)
    private readonly Dictionary<string, DateTime> _recentAlerts = new();
    private readonly TimeSpan _alertCooldown = TimeSpan.FromMinutes(3);

    public AlertEngine(InMemoryStore store, WeatherService weatherService, ILogger<AlertEngine> logger)
    {
        _store = store;
        _weatherService = weatherService;
        _logger = logger;
    }

    public async Task<List<Alert>> EvaluateAsync(Truck truck)
    {
        var alerts = new List<Alert>();

        // 1. Check route deviation
        var deviationAlert = CheckRouteDeviation(truck);
        if (deviationAlert != null) alerts.Add(deviationAlert);

        // 2. Check temperature breach (for refrigerated trucks)
        var tempAlert = CheckTemperatureBreach(truck);
        if (tempAlert != null) alerts.Add(tempAlert);

        // 3. Check low fuel
        var fuelAlert = CheckLowFuel(truck);
        if (fuelAlert != null) alerts.Add(fuelAlert);

        // 4. Check speeding
        var speedAlert = CheckSpeeding(truck);
        if (speedAlert != null) alerts.Add(speedAlert);

        // 5. Check weather ahead on route
        var weatherAlerts = await CheckWeatherAheadAsync(truck);
        alerts.AddRange(weatherAlerts);

        // Filter out alerts that were recently sent (cooldown)
        var newAlerts = alerts.Where(a => ShouldSendAlert(truck.Id, a.Type)).ToList();

        // Store and mark as sent
        foreach (var alert in newAlerts)
        {
            _store.AddAlert(alert);
            MarkAlertSent(truck.Id, alert.Type);
            _logger.LogInformation("Alert generated: {Type} for truck {TruckId} - {Message}",
                alert.Type, truck.Id, alert.Message);
        }

        return newAlerts;
    }

    private Alert? CheckRouteDeviation(Truck truck)
    {
        if (truck.PlannedRoute == null || truck.PlannedRoute.Count == 0) return null;

        // Find the closest point on the planned route to current position
        var minDistance = truck.PlannedRoute
            .Select(p => CalculateDistanceKm(truck.CurrentLat, truck.CurrentLng, p.Lat, p.Lng))
            .Min();

        var thresholdKm = 0.5; // 500 meters deviation threshold

        if (minDistance > thresholdKm)
        {
            return CreateAlert(truck, AlertType.RouteDeviation, AlertSeverity.Warning,
                $"Truck has deviated {minDistance:F1} km from the planned route.");
        }

        return null;
    }

    private Alert? CheckTemperatureBreach(Truck truck)
    {
        if (!truck.IsRefrigerated) return null;

        if (truck.CargoTemperature < truck.MinTempThreshold)
        {
            return CreateAlert(truck, AlertType.TemperatureBreach, AlertSeverity.Critical,
                $"Cargo temperature {truck.CargoTemperature:F1}°C is BELOW minimum threshold of {truck.MinTempThreshold}°C.");
        }

        if (truck.CargoTemperature > truck.MaxTempThreshold)
        {
            return CreateAlert(truck, AlertType.TemperatureBreach, AlertSeverity.Critical,
                $"Cargo temperature {truck.CargoTemperature:F1}°C is ABOVE maximum threshold of {truck.MaxTempThreshold}°C.");
        }

        return null;
    }

    private Alert? CheckLowFuel(Truck truck)
    {
        if (truck.FuelLevel < 15)
        {
            return CreateAlert(truck, AlertType.LowFuel, AlertSeverity.Warning,
                $"Fuel level is critically low at {truck.FuelLevel:F0}%. Refuelling required soon.");
        }
        return null;
    }

    private Alert? CheckSpeeding(Truck truck)
    {
        var speedLimitKmh = 90.0;
        if (truck.SpeedKmh > speedLimitKmh)
        {
            return CreateAlert(truck, AlertType.Speeding, AlertSeverity.Warning,
                $"Truck is speeding at {truck.SpeedKmh:F0} km/h (limit: {speedLimitKmh} km/h).");
        }
        return null;
    }

    private async Task<List<Alert>> CheckWeatherAheadAsync(Truck truck)
    {
        var weatherAlerts = new List<Alert>();
        if (truck.PlannedRoute == null || truck.PlannedRoute.Count == 0) return weatherAlerts;

        // Check the next 3 waypoints ahead on the route
        var lookaheadPoints = truck.PlannedRoute
            .Skip(truck.CurrentRouteIndex)
            .Take(3)
            .ToList();

        foreach (var point in lookaheadPoints)
        {
            var weather = await _weatherService.GetWeatherAsync(point.Lat, point.Lng);
            if (weather?.IsExtreme == true)
            {
                var locationName = point.LocationName ?? $"{point.Lat:F2},{point.Lng:F2}";
                var alert = CreateAlert(truck, AlertType.WeatherWarning, AlertSeverity.Warning,
                    $"Extreme weather ahead near {locationName}: {weather.Description}, " +
                    $"Temp: {weather.Temperature:F0}°C, Wind: {weather.WindSpeed:F0} km/h.");
                alert.Lat = point.Lat;
                alert.Lng = point.Lng;
                weatherAlerts.Add(alert);
                break; // One weather alert per truck per cycle is enough
            }
        }

        return weatherAlerts;
    }

    private bool ShouldSendAlert(string truckId, AlertType type)
    {
        var key = $"{truckId}_{type}";
        if (_recentAlerts.TryGetValue(key, out var lastSent))
            return DateTime.UtcNow - lastSent > _alertCooldown;
        return true;
    }

    private void MarkAlertSent(string truckId, AlertType type)
    {
        _recentAlerts[$"{truckId}_{type}"] = DateTime.UtcNow;
    }

    private static Alert CreateAlert(Truck truck, AlertType type, AlertSeverity severity, string message) => new()
    {
        TruckId = truck.Id,
        TruckName = truck.Name,
        DriverName = truck.DriverName,
        Type = type,
        Severity = severity,
        Message = message,
        Lat = truck.CurrentLat,
        Lng = truck.CurrentLng,
    };

    // Haversine formula - calculates real-world distance between two GPS coordinates
    public static double CalculateDistanceKm(double lat1, double lng1, double lat2, double lng2)
    {
        const double R = 6371;
        var dLat = ToRad(lat2 - lat1);
        var dLng = ToRad(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) *
                Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double ToRad(double deg) => deg * Math.PI / 180;
}