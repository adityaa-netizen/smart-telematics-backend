# 🚛 Smart Telematics & Predictive Alerting Platform — Backend

A .NET 10 Web API backend that ingests simulated telematics data, enriches it with live weather intelligence, and generates both rule-based and AI-powered predictive alerts for drivers and back-office teams — before risks occur.

---

## 📋 Table of Contents

- [Overview](#overview)
- [Architecture](#architecture)
- [Tech Stack](#tech-stack)
- [Project Structure](#project-structure)
- [Models](#models)
- [Services](#services)
- [REST API Endpoints](#rest-api-endpoints)
- [SignalR Hub](#signalr-hub)
- [End-to-End Data Flow](#end-to-end-data-flow)
- [Getting Started](#getting-started)

---

## Overview

The backend is responsible for:
- Simulating real-time telematics data for 4 trucks across Indian highway routes
- Storing truck state and alert history in memory
- Fetching live weather data for upcoming route waypoints
- Running rule-based alert checks every 4 seconds per truck
- Triggering Google Gemini AI to generate predictive alerts when a truck approaches a threshold
- Pushing all updates to connected React clients in real time via SignalR

---

## Architecture

```
App Starts
    │
    ▼
Program.cs — registers all services via Dependency Injection
    │
    ▼
TelematicsSimulator (BackgroundService) — starts automatically
    │
    ▼ every 4 seconds per truck
SimulateTruckMovement()
    │
    ├──► TelemetryHistory.AddReading()     — records reading for trend analysis
    │
    ├──► AlertEngine.EvaluateAsync()       — runs 5 rule-based checks
    │         │
    │         ├── Route Deviation (Haversine formula)
    │         ├── Temperature Breach
    │         ├── Low Fuel
    │         ├── Speeding
    │         └── Weather Ahead (Open-Meteo API)
    │
    ├──► AIPredictionService               — triggers only near threshold breach
    │         │
    │         ├── TelemetryHistory.GetTrend()
    │         ├── WeatherService (next 5 waypoints)
    │         ├── Builds prompt → Gemini 1.5 Flash
    │         └── Parses JSON response → Alert
    │
    └──► SignalR Hub
              ├── TruckUpdated  → all connected clients
              └── AlertReceived → all connected clients
```

---

## Tech Stack

| Technology | Purpose |
|---|---|
| .NET 10 Web API (Minimal API) | Core backend framework |
| ASP.NET Core SignalR | Real-time push communication to frontend |
| Google Gemini 1.5 Flash | AI-powered predictive alert generation |
| Mscc.GenerativeAI | .NET SDK for Gemini API |
| Open-Meteo API | Free live weather data, no API key required |
| In-Memory Storage | Truck state and alert history for demo |

---

## Project Structure

```
SmartTelematics/
├── Data/
│   ├── InMemoryStore.cs          # Thread-safe in-memory truck and alert storage
│   └── TelemetryHistory.cs       # Sliding window trend tracker per truck
├── Hubs/
│   └── TelematicsHub.cs          # SignalR hub for real-time communication
├── Models/
│   ├── Alert.cs                  # Alert model with Type and Severity enums
│   ├── RoutePoint.cs             # Single GPS waypoint on a planned route
│   ├── TelematicsReading.cs      # Point-in-time sensor data snapshot
│   ├── Truck.cs                  # Core truck model with live telemetry fields
│   └── WeatherData.cs            # Processed weather conditions with IsExtreme flag
├── Services/
│   ├── AIPredictionService.cs    # Gemini AI integration for predictive alerts
│   ├── AlertEngine.cs            # Rule-based alert evaluation with cooldown
│   ├── TelematicsSimulator.cs    # Background service simulating 4 trucks
│   └── WeatherService.cs         # Open-Meteo API integration with caching
├── appsettings.json
└── Program.cs                    # Entry point, DI registration, REST endpoints
```

---

## Models

**`Truck`**
The central model. Holds both static information (ID, name, driver, planned route as a `List<RoutePoint>`, temperature thresholds) and live telemetry (current GPS coordinates, speed, fuel level, cargo temperature, `CurrentRouteIndex`).

**`RoutePoint`**
A single GPS waypoint (lat/lng + optional location name like "Mumbai" or "Pune") that makes up a truck's planned route.

**`TelematicsReading`**
A point-in-time snapshot capturing GPS position, speed, fuel level, cargo temperature, and timestamp. Stored in `TelemetryHistory` to build trend data over time.

**`Alert`**
The output of the alert system. Contains `AlertType` (RouteDeviation, WeatherWarning, TemperatureBreach, LowFuel, Speeding), `AlertSeverity` (Info, Warning, Critical), the alert message, which truck triggered it, GPS location of the event, timestamp, and `IsAcknowledged` flag.

**`WeatherData`**
Holds processed output from Open-Meteo: temperature, wind speed, precipitation, WMO weather code, human-readable description, and the `IsExtreme` boolean used by the alert engine.

---

## Services

### `InMemoryStore`
Acts as the in-memory database for the demo. Stores:
- All trucks in a `Dictionary<string, Truck>` for O(1) lookup by truck ID
- A thread-safe `List<Alert>` capped at 500 entries, with new alerts inserted at index 0 so the most recent always appears first

Uses `lock(_lock)` on all alert operations because the simulator background thread writes alerts while the SignalR hub thread reads them on client connection — without the lock, concurrent access would corrupt the list.

---

### `TelemetryHistory`
Maintains a sliding window of the last 10 readings per truck using a `Queue<TelematicsReading>`. When an 11th reading arrives, the oldest is automatically dequeued.

`GetTrend()` computes:
- **Fuel drain rate** — difference between first and last fuel reading divided by elapsed minutes. Tells us how fast the truck is consuming fuel right now
- **Temperature trend** — average change in cargo temperature per reading. Positive means rising, negative means falling
- **Average and max speed** — across the current window for behaviour pattern analysis

This trend data is what makes AI predictions meaningful — instead of just knowing current fuel is 19%, Gemini knows the drain rate is 0.4%/min and can calculate exactly when it will breach the critical threshold.

---

### `WeatherService`
Calls the **Open-Meteo API** — completely free, no API key required. Fetches `temperature_2m`, `wind_speed_10m`, `precipitation`, and `weather_code` (WMO standard) for any GPS coordinate.

**WMO code mapping** — codes are mapped to human-readable descriptions: 0 = Clear sky, 61–65 = Rain, 71–75 = Snow, 95 = Thunderstorm, 96/99 = Thunderstorm with hail, etc.

**`IsExtreme` logic** flags weather as extreme if:
- Weather code ≥ 80 (heavy rain showers, snow showers, or thunderstorms)
- Wind speed > 60 km/h
- Precipitation > 10 mm
- Temperature > 42°C or < -10°C

**Caching** — results are cached for 10 minutes per location (coordinates rounded to 2 decimal places, ~1km precision). Without caching, 4 trucks each checking 5 waypoints every 4 seconds would make 300 API calls per minute and hit rate limits immediately.

---

### `AlertEngine`
Runs 5 deterministic rule-based checks on every truck every 4 seconds:

**1. Route Deviation Detection**
Uses the **Haversine formula** to calculate real-world distance (in km) between the truck's current GPS position and every waypoint on its planned route. Takes the minimum distance. If the closest waypoint is more than **500 metres** away, a route deviation Warning is generated.

The Haversine formula converts lat/lng differences to radians and applies trigonometric functions to account for Earth's curvature (radius 6,371 km). Simple Euclidean distance cannot be used for GPS coordinates because Earth's curvature causes significant errors at scale.

**2. Temperature Breach Monitoring**
Only runs for trucks where `IsRefrigerated = true`. Compares `CargoTemperature` against `MinTempThreshold` and `MaxTempThreshold`. A breach generates a Critical alert — cargo like pharmaceuticals or vaccines can be destroyed within minutes of a temperature breach.

**3. Low Fuel Detection**
Triggers a Warning when `FuelLevel` drops below 15%.

**4. Speeding Detection**
Triggers a Warning when `SpeedKmh` exceeds 90 km/h.

**5. Weather-Based Predictive Check**
Checks the **next 3 upcoming waypoints** on the truck's planned route (not the current location) by calling `WeatherService` for each. If extreme weather is detected at any upcoming waypoint, a Warning alert fires before the truck reaches that area — giving drivers and back-office teams time to re-route or prepare.

**Alert Cooldown**
Each truck-alertType combination has a **3-minute cooldown** tracked in a `Dictionary<string, DateTime>`. Without this, a truck with 13% fuel would flood the dashboard with hundreds of identical LowFuel alerts every 4 seconds.

---

### `AIPredictionService`
Integrates with **Google Gemini 1.5 Flash** for intelligent predictive alerting. Unlike rule-based checks that react to current values, Gemini reasons over trends and future conditions to predict risks before they happen.

**`ShouldRunPrediction()`** — a smart gate that decides whether to call the AI for a given truck. It checks pre-breach conditions:
- Fuel between **15–25%** (approaching but not yet at the critical threshold)
- Speed between **80–90 km/h** (approaching the 90 km/h limit)
- Cargo temperature within **2°C** of either min or max threshold
- Fuel draining faster than **0.5% per minute**
- Cargo temperature changing faster than **0.3°C per reading**

A **2-minute per-truck AI cooldown** also applies. This means Gemini is called only when genuinely needed — a few times per truck per hour — not on every 4-second cycle.

**`BuildFullPrompt()`** — constructs a rich, detailed prompt containing:
- Truck identity and driver info
- Current sensor readings (speed, fuel, temperature, GPS)
- Trend analysis from `TelemetryHistory` (drain rate, temp trend, avg/max speed)
- Remaining route waypoints with location names
- Live weather conditions at each of the next 5 upcoming waypoints

**Gemini Response Format** — the prompt instructs Gemini to respond only with a strict JSON structure:
```json
{
  "shouldAlert": true,
  "severity": "Warning",
  "alertType": "LowFuel",
  "message": "Based on current fuel drain rate...",
  "confidence": 0.89,
  "estimatedTimeToBreachMinutes": 11
}
```

**`ParseAiResponse()`** — strips any markdown code fences Gemini may add, parses the JSON, maps string values to enums, and builds a full `Alert` object. The final message is prefixed with the robot emoji and includes confidence percentage and estimated time to breach so users know this is an AI prediction and how confident it is.

---

### `TelematicsSimulator`
A .NET **`BackgroundService`** — runs `ExecuteAsync()` in a background thread automatically from app startup to shutdown.

**`InitializeTrucks()`** — creates 4 trucks on real Indian highway routes, each configured to trigger different alert scenarios:

| Truck | Route | Alert Scenario |
|---|---|---|
| T001 — MH-12 Express (Rajesh Kumar) | Mumbai → Pune | Normal baseline, no alerts |
| T002 — DL-Jaipur Haul (Amit Sharma) | Delhi → Jaipur | Starts at 22% fuel, 15% chance of route deviation per cycle |
| T003 — KA-Chennai Fast (Suresh Reddy) | Bangalore → Chennai | 20% chance of speeding above 90 km/h per cycle |
| T004 — HYD Reefer Unit (Mohammed Ali) | Hyderabad → Nagpur | Refrigerated (2°C–8°C), 10% chance of 4°C temperature spike per cycle |

**`SimulateTruckMovement()`** — advances each truck to its next waypoint and applies:
- Tiny GPS noise (±0.001°, ~100m) to simulate real GPS imprecision
- Larger noise for T002 (±0.01°, ~1km) on deviation cycles to trigger route deviation alerts
- Random speed in the 55–88 km/h range, with occasional spikes for T003
- Gradual fuel drain of up to 0.3% per cycle
- Random temperature fluctuation for T004 with occasional 4°C spikes

**The main loop** — every 4 seconds:
1. Moves each truck to its next waypoint
2. Records reading to `TelemetryHistory`
3. Runs `AlertEngine` for rule-based checks
4. Checks `AIPredictionService.ShouldRunPrediction()` — calls Gemini if true
5. Pushes `TruckUpdated` via SignalR to all connected clients
6. Pushes `AlertReceived` via SignalR for each new alert generated

---

### `TelematicsHub` (SignalR)
Manages persistent WebSocket connections between the backend and all connected browser clients.

**`OnConnectedAsync()`** — fires when a new client connects. Immediately sends that client the current state of all trucks and the last 50 alerts so the dashboard is populated instantly without waiting for the next simulator cycle.

**`AcknowledgeAlert()`** — a hub method clients can invoke directly over the WebSocket. Marks the alert as acknowledged in `InMemoryStore` and broadcasts `AlertAcknowledged` to ALL connected clients so every open dashboard updates simultaneously without a page refresh.

Server-to-client pushes are sent from `TelematicsSimulator` using `IHubContext<TelematicsHub>` — since the simulator is a background service (not a hub class), it uses the hub context to reach all connected clients.

---

## REST API Endpoints

| Method | Endpoint | Description |
|---|---|---|
| GET | `/api/trucks` | Returns all trucks and their current state |
| GET | `/api/trucks/{id}` | Returns a specific truck by ID |
| GET | `/api/alerts` | Returns the last 50 alerts |
| GET | `/api/alerts/{truckId}` | Returns alerts for a specific truck |
| PATCH | `/api/alerts/{alertId}/acknowledge` | Marks an alert as acknowledged |

---

## SignalR Hub

**Hub URL:** `/hubs/telematics`

| Event | Direction | Payload | Description |
|---|---|---|---|
| `InitialState` | Server → Client | `{ trucks, recentAlerts }` | Sent once on connection with full current state |
| `TruckUpdated` | Server → Client | `Truck` object | Live position and telemetry every 4 seconds |
| `AlertReceived` | Server → Client | `Alert` object | Pushed instantly when a new alert is generated |
| `AlertAcknowledged` | Server → Client | `alertId` string | Broadcast to all clients when any alert is acknowledged |
| `AcknowledgeAlert` | Client → Server | `alertId` string | Client invokes this to acknowledge an alert |

---

## End-to-End Data Flow

Here is the complete journey from simulator tick to alert appearing on screen:

1. `TelematicsSimulator` moves **T002 (DL-Jaipur Haul)** to the next waypoint on the Delhi → Jaipur route
2. Reading is saved to `TelemetryHistory` — after 10 readings, trend data is available
3. `AlertEngine` runs all 5 checks — fuel is 19.5%, no rule-based alert yet
4. `ShouldRunPrediction()` returns **true** — fuel is in the 15–25% warning zone and 2-minute cooldown has passed
5. `GeneratePredictiveAlertAsync()` builds the full prompt with fuel drain rate 0.4%/min, remaining route, and weather at each upcoming stop
6. Gemini reasons: at 0.4%/min drain rate, fuel will reach 15% critical in approximately **11 minutes**, before reaching Rewari — recommends refuelling at Gurgaon
7. Gemini returns JSON: `shouldAlert: true, severity: Warning, alertType: LowFuel, confidence: 0.89, estimatedTimeToBreachMinutes: 11`
8. `ParseAiResponse()` creates an Alert with message:
   > *"🤖 AI Prediction (Confidence: 89%): Based on current fuel consumption rate of 0.4% per minute, DL-Jaipur Haul will reach critically low fuel levels before reaching Rewari. Immediate refuelling at Gurgaon is strongly recommended. Estimated time to breach: ~11 minutes."*
9. Alert saved to `InMemoryStore`
10. SignalR pushes `TruckUpdated` and `AlertReceived` to all connected React clients
11. Total time from Gemini response to alert on screen: **under 2 seconds**

---

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10)
- [Visual Studio 2022](https://visualstudio.microsoft.com)
- A free [Google AI Studio](https://aistudio.google.com) API key for Gemini

### Setup

1. Clone the repository and open `SmartTelematics.sln` in Visual Studio
2. Add your Gemini API key to `appsettings.json`:
```json
{
  "Gemini": {
    "ApiKey": "YOUR_GEMINI_API_KEY_HERE",
    "Model": "gemini-1.5-flash"
  }
}
```
3. Press **F5** to run — the simulator starts automatically on launch
4. Backend runs on `https://localhost:7214` and `http://localhost:5065`

### NuGet Package Used

```powershell
Install-Package Mscc.GenerativeAI
```
