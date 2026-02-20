using SmartTelematics.Models;

namespace SmartTelematics.Data;

public class InMemoryStore
{
    // All trucks being tracked
    public Dictionary<string, Truck> Trucks { get; } = new();

    // Alert history (most recent 500)
    private readonly List<Alert> _alerts = new();
    private readonly object _lock = new();

    public void AddAlert(Alert alert)
    {
        lock (_lock)
        {
            _alerts.Insert(0, alert);
            if (_alerts.Count > 500)
                _alerts.RemoveAt(_alerts.Count - 1);
        }
    }

    public List<Alert> GetAlerts(int count = 50)
    {
        lock (_lock)
        {
            return _alerts.Take(count).ToList();
        }
    }

    public List<Alert> GetAlertsForTruck(string truckId)
    {
        lock (_lock)
        {
            return _alerts.Where(a => a.TruckId == truckId).Take(20).ToList();
        }
    }

    public void AcknowledgeAlert(Guid alertId)
    {
        lock (_lock)
        {
            var alert = _alerts.FirstOrDefault(a => a.Id == alertId);
            if (alert != null) alert.IsAcknowledged = true;
        }
    }
}