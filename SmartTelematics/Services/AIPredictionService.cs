using Mscc.GenerativeAI;
using SmartTelematics.Data;
using SmartTelematics.Models;
using System.Text.Json;

namespace SmartTelematics.Services;

public class AIPredictionService
{
    private readonly IConfiguration _config;
    private readonly ILogger<AIPredictionService> _logger;
    private readonly WeatherService _weatherService;
    private readonly TelemetryHistory _history;

    // Cooldown per truck to avoid calling AI too frequently
    private readonly Dictionary<string, DateTime> _lastAiCall = new();
    private readonly TimeSpan _aiCooldown = TimeSpan.FromMinutes(2);

    public AIPredictionService(
        IConfiguration config,
        ILogger<AIPredictionService> logger,
        WeatherService weatherService,
        TelemetryHistory history)
    {
        _config = config;
        _weatherService = weatherService;
        _history = history;
        _logger = logger;
    }

    // Decide if this truck needs AI prediction right now
    public bool ShouldRunPrediction(Truck truck)
    {
        // Check cooldown first
        if (_lastAiCall.TryGetValue(truck.Id, out var lastCall) &&
            DateTime.UtcNow - lastCall < _aiCooldown)
            return false;

        // Pre-breach conditions - AI triggers only when approaching a threshold
        bool fuelWarningZone = truck.FuelLevel is > 15 and <= 25;
        bool speedWarningZone = truck.SpeedKmh is > 80 and <= 90;

        bool tempWarningZone = truck.IsRefrigerated && (
            truck.CargoTemperature <= truck.MinTempThreshold + 2 ||
            truck.CargoTemperature >= truck.MaxTempThreshold - 2
        );

        var trend = _history.GetTrend(truck.Id);
        bool fuelDrainingFast = trend.FuelDrainRatePerMinute > 0.5;
        bool tempRisingFast = truck.IsRefrigerated && Math.Abs(trend.TempTrend) > 0.3;

        return fuelWarningZone || speedWarningZone || tempWarningZone ||
               fuelDrainingFast || tempRisingFast;
    }

    public async Task<Alert?> GeneratePredictiveAlertAsync(Truck truck)
    {
        try
        {
            _lastAiCall[truck.Id] = DateTime.UtcNow;

            var trend = _history.GetTrend(truck.Id);
            var weatherAhead = await GetWeatherSummaryAheadAsync(truck);
            var remainingRoute = GetRemainingRouteSummary(truck);
            var fullPrompt = BuildFullPrompt(truck, trend, weatherAhead, remainingRoute);

            var apiKey = _config["Gemini:ApiKey"];
            var modelName = _config["Gemini:Model"] ?? "gemini-1.5-flash";

            var googleAI = new GoogleAI(apiKey);
            var model = googleAI.GenerativeModel(modelName);

            var response = await model.GenerateContent(fullPrompt);
            var content = response.Text;

            if (string.IsNullOrWhiteSpace(content))
            {
                _logger.LogWarning("Empty response from Gemini for truck {TruckId}", truck.Id);
                return null;
            }

            return ParseAiResponse(content, truck);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AI prediction failed for truck {TruckId}", truck.Id);
            return null;
        }
    }

    private string BuildFullPrompt(Truck truck, TrendSummary trend,
    string weatherAhead, string remainingRoute)
    {
        var tempThresholdLine = truck.IsRefrigerated
            ? $"- Cargo Temp Thresholds: {truck.MinTempThreshold}°C to {truck.MaxTempThreshold}°C"
            : "";

        var tempTrendSign = trend.TempTrend > 0 ? "+" : "";

        return "You are an intelligent telematics AI assistant for a fleet management system.\n" +
               "Your job is to analyze truck sensor data trends and predict risks BEFORE they happen.\n\n" +
               "You must respond ONLY with a valid JSON object in this exact format, no markdown, no extra text:\n" +
               "{\n" +
               "  \"shouldAlert\": true or false,\n" +
               "  \"severity\": \"Warning\" or \"Critical\" or \"Info\",\n" +
               "  \"alertType\": \"LowFuel\" or \"TemperatureBreach\" or \"Speeding\" or \"RouteDeviation\" or \"WeatherWarning\",\n" +
               "  \"message\": \"Your detailed predictive message here\",\n" +
               "  \"confidence\": 0.0 to 1.0,\n" +
               "  \"estimatedTimeToBreachMinutes\": number or null\n" +
               "}\n\n" +
               "Rules:\n" +
               "- Only set shouldAlert=true if you genuinely predict a risk within the next 30 minutes\n" +
               "- Be specific: mention estimated times, distances, and recommended actions\n" +
               "- Message should be actionable and clear for a truck driver or fleet manager\n" +
               "- Consider trends, not just current values\n" +
               "- If no real risk is predicted, return shouldAlert=false\n\n" +
               "TRUCK INFO:\n" +
               $"- ID: {truck.Id} | Name: {truck.Name}\n" +
               $"- Driver: {truck.DriverName}\n" +
               $"- Is Refrigerated: {truck.IsRefrigerated}\n" +
               $"{tempThresholdLine}\n\n" +
               "CURRENT READINGS:\n" +
               $"- Speed: {truck.SpeedKmh:F1} km/h (limit: 90 km/h)\n" +
               $"- Fuel Level: {truck.FuelLevel:F1}%\n" +
               $"- Cargo Temperature: {truck.CargoTemperature:F1}°C\n" +
               $"- Location: {truck.CurrentLat:F4}, {truck.CurrentLng:F4}\n\n" +
               $"TREND ANALYSIS (last {trend.ReadingCount} readings over {trend.SpanMinutes:F1} minutes):\n" +
               $"- Fuel drain rate: {trend.FuelDrainRatePerMinute:F3}% per minute\n" +
               $"- Average speed: {trend.AvgSpeed:F1} km/h | Max speed: {trend.MaxSpeed:F1} km/h\n" +
               $"- Temperature trend: {tempTrendSign}{trend.TempTrend:F2}°C per reading\n" +
               $"- Average cargo temperature: {trend.AvgTemp:F1}°C\n\n" +
               "REMAINING ROUTE:\n" +
               $"{remainingRoute}\n\n" +
               "WEATHER AHEAD ON ROUTE:\n" +
               $"{weatherAhead}\n\n" +
               "Based on these trends, predict if any threshold will be breached in the next 30 minutes.\n" +
               "Provide specific estimated times and recommended actions.\n" +
               "Remember: respond ONLY with the JSON object, no other text.";
    }

    private async Task<string> GetWeatherSummaryAheadAsync(Truck truck)
    {
        if (truck.PlannedRoute == null || truck.PlannedRoute.Count == 0)
            return "No route data available";

        var summaries = new List<string>();
        var nextPoints = truck.PlannedRoute
            .Skip(truck.CurrentRouteIndex)
            .Take(5)
            .ToList();

        foreach (var point in nextPoints)
        {
            var weather = await _weatherService.GetWeatherAsync(point.Lat, point.Lng);
            if (weather != null)
            {
                summaries.Add($"  - {point.LocationName ?? "Waypoint"}: " +
                              $"{weather.Description}, Temp: {weather.Temperature:F0}°C, " +
                              $"Wind: {weather.WindSpeed:F0} km/h, " +
                              $"Precip: {weather.Precipitation:F1}mm" +
                              $"{(weather.IsExtreme ? " EXTREME WEATHER" : "")}");
            }
        }

        return summaries.Count > 0
            ? string.Join("\n", summaries)
            : "Weather data unavailable";
    }

    private string GetRemainingRouteSummary(Truck truck)
    {
        if (truck.PlannedRoute == null || truck.PlannedRoute.Count == 0)
            return "No route data";

        var remaining = truck.PlannedRoute
            .Skip(truck.CurrentRouteIndex)
            .ToList();

        var waypoints = remaining
            .Where(p => p.LocationName != null)
            .Select(p => p.LocationName!)
            .ToList();

        return $"  - Remaining waypoints: {remaining.Count}\n" +
               $"  - Upcoming stops: {string.Join(" -> ", waypoints.Take(5))}";
    }

    private Alert? ParseAiResponse(string json, Truck truck)
    {
        try
        {
            // Strip markdown code blocks if Gemini wraps response in them
            json = json.Trim();
            if (json.StartsWith("```"))
            {
                var lines = json.Split('\n').ToList();
                json = lines
                    .Skip(1)
                    .TakeWhile(l => !l.StartsWith("```"))
                    .Aggregate((a, b) => a + "\n" + b);
            }

            var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.GetProperty("shouldAlert").GetBoolean())
            {
                _logger.LogInformation("Gemini decided no alert needed for truck {TruckId}", truck.Id);
                return null;
            }

            var severityStr = root.GetProperty("severity").GetString() ?? "Warning";
            var alertTypeStr = root.GetProperty("alertType").GetString() ?? "WeatherWarning";
            var message = root.GetProperty("message").GetString() ?? "AI detected a potential risk.";
            var confidence = root.TryGetProperty("confidence", out var c) ? c.GetDouble() : 0.8;
            var eta = root.TryGetProperty("estimatedTimeToBreachMinutes", out var e) &&
                      e.ValueKind != JsonValueKind.Null ? e.GetDouble() : (double?)null;

            if (!Enum.TryParse<AlertSeverity>(severityStr, out var severity))
                severity = AlertSeverity.Warning;
            if (!Enum.TryParse<AlertType>(alertTypeStr, out var alertType))
                alertType = AlertType.WeatherWarning;

            var etaText = eta.HasValue ? $" Estimated time to breach: ~{eta:F0} minutes." : "";
            var fullMessage = $"🤖 AI Prediction (Confidence: {confidence:P0}): {message}{etaText}";

            return new Alert
            {
                TruckId = truck.Id,
                TruckName = truck.Name,
                DriverName = truck.DriverName,
                Type = alertType,
                Severity = severity,
                Message = fullMessage,
                Lat = truck.CurrentLat,
                Lng = truck.CurrentLng,
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to parse Gemini response: {Json}", json);
            return null;
        }
    }
}