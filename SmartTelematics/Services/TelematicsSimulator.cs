using Microsoft.AspNetCore.SignalR;
using SmartTelematics.Data;
using SmartTelematics.Hubs;
using SmartTelematics.Models;
using SmartTelematics.Services;

namespace SmartTelematics.Services;

public class TelematicsSimulator : BackgroundService
{
    private readonly InMemoryStore _store;
    private readonly AlertEngine _alertEngine;
    private readonly AIPredictionService _aiPrediction;
    private readonly TelemetryHistory _history;
    private readonly IHubContext<TelematicsHub> _hubContext;
    private readonly ILogger<TelematicsSimulator> _logger;
    private readonly Random _random = new();

    public TelematicsSimulator(
        InMemoryStore store,
        AlertEngine alertEngine,
        AIPredictionService aiPrediction,
        TelemetryHistory history,
        IHubContext<TelematicsHub> hubContext,
        ILogger<TelematicsSimulator> logger)
    {
        _store = store;
        _alertEngine = alertEngine;
        _aiPrediction = aiPrediction;
        _history = history;
        _hubContext = hubContext;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        InitializeTrucks();
        _logger.LogInformation("Telematics Simulator started with {Count} trucks", _store.Trucks.Count);

        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (var truck in _store.Trucks.Values)
            {
                SimulateTruckMovement(truck);

                // Record reading in history for trend analysis
                _history.AddReading(new TelematicsReading
                {
                    TruckId = truck.Id,
                    Lat = truck.CurrentLat,
                    Lng = truck.CurrentLng,
                    SpeedKmh = truck.SpeedKmh,
                    FuelLevel = truck.FuelLevel,
                    CargoTemperature = truck.CargoTemperature,
                    Timestamp = DateTime.UtcNow
                });

                // Rule-based alerts (always run)
                var alerts = await _alertEngine.EvaluateAsync(truck);

                // AI predictive alerts (only when near a threshold)
                if (_aiPrediction.ShouldRunPrediction(truck))
                {
                    _logger.LogInformation("Running AI prediction for truck {TruckId}", truck.Id);
                    var aiAlert = await _aiPrediction.GeneratePredictiveAlertAsync(truck);
                    if (aiAlert != null)
                    {
                        _store.AddAlert(aiAlert);
                        alerts.Add(aiAlert);
                        _logger.LogInformation("AI alert generated for {TruckId}: {Message}",
                            truck.Id, aiAlert.Message);
                    }
                }

                // Push to frontend
                await _hubContext.Clients.All.SendAsync("TruckUpdated", truck, stoppingToken);

                foreach (var alert in alerts)
                    await _hubContext.Clients.All.SendAsync("AlertReceived", alert, stoppingToken);
            }

            await Task.Delay(TimeSpan.FromSeconds(4), stoppingToken);
        }
    }

    private void SimulateTruckMovement(Truck truck)
    {
        var route = truck.PlannedRoute;
        if (route.Count == 0) return;

        if (truck.CurrentRouteIndex < route.Count - 1)
            truck.CurrentRouteIndex++;
        else
            truck.CurrentRouteIndex = 0;

        var targetPoint = route[truck.CurrentRouteIndex];

        var deviationTruck = "T002";
        if (truck.Id == deviationTruck && _random.NextDouble() < 0.15)
        {
            truck.CurrentLat = targetPoint.Lat + (_random.NextDouble() - 0.5) * 0.02;
            truck.CurrentLng = targetPoint.Lng + (_random.NextDouble() - 0.5) * 0.02;
        }
        else
        {
            truck.CurrentLat = targetPoint.Lat + (_random.NextDouble() - 0.5) * 0.002;
            truck.CurrentLng = targetPoint.Lng + (_random.NextDouble() - 0.5) * 0.002;
        }

        truck.SpeedKmh = truck.Id == "T003" && _random.NextDouble() < 0.2
            ? _random.Next(95, 120)
            : _random.Next(55, 88);

        truck.FuelLevel = Math.Max(5, truck.FuelLevel - _random.NextDouble() * 0.3);

        if (truck.IsRefrigerated)
        {
            truck.CargoTemperature += (_random.NextDouble() - 0.5) * 0.8;
            if (truck.Id == "T004" && _random.NextDouble() < 0.1)
                truck.CargoTemperature += 4;
        }

        truck.LastUpdated = DateTime.UtcNow;
    }

    private void InitializeTrucks()
    {
        var mumbaiPuneRoute = new List<RoutePoint>
        {
            new() { Lat = 19.0760, Lng = 72.8777, LocationName = "Mumbai" },
            new() { Lat = 19.0178, Lng = 73.0290, LocationName = "Khopoli" },
            new() { Lat = 18.9068, Lng = 73.1278, LocationName = "Khandala" },
            new() { Lat = 18.8553, Lng = 73.2411, LocationName = "Lonavala" },
            new() { Lat = 18.8004, Lng = 73.5556, LocationName = "Talegaon" },
            new() { Lat = 18.5204, Lng = 73.8567, LocationName = "Pune" },
        };

        var delhiJaipurRoute = new List<RoutePoint>
        {
            new() { Lat = 28.6139, Lng = 77.2090, LocationName = "Delhi" },
            new() { Lat = 28.3854, Lng = 77.1254, LocationName = "Gurgaon" },
            new() { Lat = 27.9130, Lng = 76.6152, LocationName = "Rewari" },
            new() { Lat = 27.5706, Lng = 76.1196, LocationName = "Shahjahanpur" },
            new() { Lat = 27.2046, Lng = 75.7679, LocationName = "Jaipur" },
        };

        var bangaloreChennaiRoute = new List<RoutePoint>
        {
            new() { Lat = 12.9716, Lng = 77.5946, LocationName = "Bangalore" },
            new() { Lat = 12.8437, Lng = 77.6631, LocationName = "Electronic City" },
            new() { Lat = 12.5161, Lng = 78.2130, LocationName = "Hosur" },
            new() { Lat = 12.2253, Lng = 78.8536, LocationName = "Krishnagiri" },
            new() { Lat = 12.9249, Lng = 79.1325, LocationName = "Vellore" },
            new() { Lat = 13.0827, Lng = 80.2707, LocationName = "Chennai" },
        };

        var hyderabadNagpurRoute = new List<RoutePoint>
        {
            new() { Lat = 17.3850, Lng = 78.4867, LocationName = "Hyderabad" },
            new() { Lat = 17.9647, Lng = 79.5941, LocationName = "Warangal" },
            new() { Lat = 18.4386, Lng = 79.1288, LocationName = "Nizamabad" },
            new() { Lat = 19.1504, Lng = 79.1967, LocationName = "Adilabad" },
            new() { Lat = 21.1458, Lng = 79.0882, LocationName = "Nagpur" },
        };

        _store.Trucks["T001"] = new Truck
        {
            Id = "T001",
            Name = "MH-12 Express",
            DriverName = "Rajesh Kumar",
            CurrentLat = 19.0760,
            CurrentLng = 72.8777,
            FuelLevel = 78,
            SpeedKmh = 65,
            IsRefrigerated = false,
            PlannedRoute = mumbaiPuneRoute
        };

        _store.Trucks["T002"] = new Truck
        {
            Id = "T002",
            Name = "DL-Jaipur Haul",
            DriverName = "Amit Sharma",
            CurrentLat = 28.6139,
            CurrentLng = 77.2090,
            FuelLevel = 22,
            SpeedKmh = 72,
            IsRefrigerated = false,
            PlannedRoute = delhiJaipurRoute
        };

        _store.Trucks["T003"] = new Truck
        {
            Id = "T003",
            Name = "KA-Chennai Fast",
            DriverName = "Suresh Reddy",
            CurrentLat = 12.9716,
            CurrentLng = 77.5946,
            FuelLevel = 55,
            SpeedKmh = 85,
            IsRefrigerated = false,
            PlannedRoute = bangaloreChennaiRoute
        };

        _store.Trucks["T004"] = new Truck
        {
            Id = "T004",
            Name = "HYD Reefer Unit",
            DriverName = "Mohammed Ali",
            CurrentLat = 17.3850,
            CurrentLng = 78.4867,
            FuelLevel = 68,
            SpeedKmh = 60,
            IsRefrigerated = true,
            MinTempThreshold = 2,
            MaxTempThreshold = 8,
            CargoTemperature = 6.5,
            PlannedRoute = hyderabadNagpurRoute
        };
    }
}