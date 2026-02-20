using SmartTelematics.Data;
using SmartTelematics.Hubs;
using SmartTelematics.Services;

var builder = WebApplication.CreateBuilder(args);

// ---- Register Services ----
builder.Services.AddSingleton<InMemoryStore>();
builder.Services.AddSingleton<TelemetryHistory>();      
builder.Services.AddSingleton<AlertEngine>();
builder.Services.AddSingleton<AIPredictionService>();   
builder.Services.AddHttpClient<WeatherService>();
builder.Services.AddHostedService<TelematicsSimulator>();

builder.Services.AddSignalR();

builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactApp", policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "https://localhost:5173",
                "http://localhost:3000",
                "https://localhost:3000"
              )
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

builder.Services.AddControllers();

var app = builder.Build();

app.UseCors("ReactApp");
app.MapControllers();
app.MapHub<TelematicsHub>("/hubs/telematics");

app.MapGet("/api/trucks", (InMemoryStore store) =>
    Results.Ok(store.Trucks.Values.ToList()));

app.MapGet("/api/trucks/{id}", (string id, InMemoryStore store) =>
    store.Trucks.TryGetValue(id, out var truck)
        ? Results.Ok(truck)
        : Results.NotFound());

app.MapGet("/api/alerts", (InMemoryStore store, int count = 50) =>
    Results.Ok(store.GetAlerts(count)));

app.MapGet("/api/alerts/{truckId}", (string truckId, InMemoryStore store) =>
    Results.Ok(store.GetAlertsForTruck(truckId)));

app.MapPatch("/api/alerts/{alertId}/acknowledge", (string alertId, InMemoryStore store) =>
{
    if (Guid.TryParse(alertId, out var id))
    {
        store.AcknowledgeAlert(id);
        return Results.Ok();
    }
    return Results.BadRequest("Invalid alert ID");
});

app.Run();