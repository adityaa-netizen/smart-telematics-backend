namespace SmartTelematics.Models;

public class WeatherData
{
    public double Lat { get; set; }
    public double Lng { get; set; }
    public double Temperature { get; set; }
    public double WindSpeed { get; set; }
    public double Precipitation { get; set; }
    public int WeatherCode { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool IsExtreme { get; set; }
}