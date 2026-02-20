using SmartTelematics.Models;

namespace SmartTelematics.Data;

public class TelemetryHistory
{
    private readonly Dictionary<string, Queue<TelematicsReading>> _history = new();
    private const int MaxReadingsPerTruck = 10;

    public void AddReading(TelematicsReading reading)
    {
        if (!_history.ContainsKey(reading.TruckId))
            _history[reading.TruckId] = new Queue<TelematicsReading>();

        var queue = _history[reading.TruckId];
        queue.Enqueue(reading);

        if (queue.Count > MaxReadingsPerTruck)
            queue.Dequeue();
    }

    public List<TelematicsReading> GetHistory(string truckId)
    {
        return _history.TryGetValue(truckId, out var queue)
            ? queue.ToList()
            : new List<TelematicsReading>();
    }

    public TrendSummary GetTrend(string truckId)
    {
        var readings = GetHistory(truckId);
        if (readings.Count < 2)
            return new TrendSummary();

        var first = readings.First();
        var last = readings.Last();
        var count = readings.Count;

        return new TrendSummary
        {
            FuelDrainRatePerMinute = (first.FuelLevel - last.FuelLevel) /
                                     Math.Max(1, (last.Timestamp - first.Timestamp).TotalMinutes),
            AvgSpeed = readings.Average(r => r.SpeedKmh),
            MaxSpeed = readings.Max(r => r.SpeedKmh),
            TempTrend = count > 1 ? (last.CargoTemperature - first.CargoTemperature) / count : 0,
            AvgTemp = readings.Average(r => r.CargoTemperature),
            ReadingCount = count,
            SpanMinutes = (last.Timestamp - first.Timestamp).TotalMinutes
        };
    }
}

public class TrendSummary
{
    public double FuelDrainRatePerMinute { get; set; }
    public double AvgSpeed { get; set; }
    public double MaxSpeed { get; set; }
    public double TempTrend { get; set; }  // positive = rising, negative = falling
    public double AvgTemp { get; set; }
    public int ReadingCount { get; set; }
    public double SpanMinutes { get; set; }
}