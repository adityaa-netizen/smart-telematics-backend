namespace SmartTelematics.Models;

public class Truck
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public double CurrentLat { get; set; }
    public double CurrentLng { get; set; }
    public double SpeedKmh { get; set; }
    public double FuelLevel { get; set; }
    public double CargoTemperature { get; set; }
    public bool IsRefrigerated { get; set; }
    public double MinTempThreshold { get; set; }
    public double MaxTempThreshold { get; set; }
    public string Status { get; set; } = "Active";
    public List<RoutePoint> PlannedRoute { get; set; } = new();
    public int CurrentRouteIndex { get; set; } = 0;
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}