using Microsoft.AspNetCore.SignalR;
using SmartTelematics.Data;

namespace SmartTelematics.Hubs;

public class TelematicsHub : Hub
{
    private readonly InMemoryStore _store;

    public TelematicsHub(InMemoryStore store)
    {
        _store = store;
    }

    // Called when a client first connects - send them current state
    public override async Task OnConnectedAsync()
    {
        // Send all current truck positions to the newly connected client
        await Clients.Caller.SendAsync("InitialState", new
        {
            Trucks = _store.Trucks.Values.ToList(),
            RecentAlerts = _store.GetAlerts(50)
        });

        await base.OnConnectedAsync();
    }

    // Client can call this to acknowledge an alert
    public async Task AcknowledgeAlert(string alertId)
    {
        if (Guid.TryParse(alertId, out var id))
        {
            _store.AcknowledgeAlert(id);
            await Clients.All.SendAsync("AlertAcknowledged", alertId);
        }
    }
}