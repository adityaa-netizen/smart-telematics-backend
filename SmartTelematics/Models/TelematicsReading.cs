namespace SmartTelematics.Models;

public class TelematicsReading
{
    public string TruckId { get; set; } = string.Empty;
    public double Lat { get; set; }
    public double Lng { get; set; }
    public double SpeedKmh { get; set; }
    public double FuelLevel { get; set; }
    public double CargoTemperature { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}