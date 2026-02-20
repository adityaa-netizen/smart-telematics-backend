namespace SmartTelematics.Models;

public enum AlertSeverity { Info, Warning, Critical }
public enum AlertType { RouteDeviation, WeatherWarning, TemperatureBreach, LowFuel, Speeding }

public class Alert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TruckId { get; set; } = string.Empty;
    public string TruckName { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public AlertType Type { get; set; }
    public AlertSeverity Severity { get; set; }
    public string Message { get; set; } = string.Empty;
    public double Lat { get; set; }
    public double Lng { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public bool IsAcknowledged { get; set; } = false;
}