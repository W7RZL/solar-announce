# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Solar-announce is a Dockerized ASP.NET Core Web API that produces a daily solar report from Home Assistant energy sensors. When triggered via HTTP (typically by a Home Assistant automation at sunset), it fetches today's hourly kWh data from HA's statistics API via WebSocket, renders a bar chart PNG via ScottPlot, and optionally emails a daily report with the chart attached. Home Assistant handles scheduling and TTS announcements natively.

## Build & Run

```bash
# Build and run via docker-compose (recommended)
docker-compose up --build

# Build just the Docker image
docker build -t solar-announce .

# Build the .NET project locally (requires .NET 10 SDK)
dotnet build src/SolarAnnounce/SolarAnnounce.csproj

# Run tests
dotnet test tests/SolarAnnounce.Tests/

# Run a single test
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~TestClassName.TestMethodName"
```

## API

The service listens on port 8117.

### `GET /solarproduction`

Fetches solar production from Home Assistant.

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `email` | bool | `false` | Send email report with chart PNG attachment |
| `date` | string | _(today)_ | Historical date override in `YYYY-MM-DD` (local). Enables replaying a specific day. |
| `focus` | bool | `false` | Clip chart X axis to the "interesting" window — one hour before sunrise to the current hour (today) or one hour after sunset (historical). |

**Response**: Plain text energy string (e.g. `12.71kWh`), or `unobtainable.` on any upstream failure.

```bash
# Text only
curl http://localhost:8117/solarproduction

# Text + email (today)
curl "http://localhost:8117/solarproduction?email=true"

# Regenerate a past day with a focused chart
curl "http://localhost:8117/solarproduction?email=true&date=2026-04-10&focus=true"
```

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. The `.env` file is gitignored — never commit secrets. Network info (hostnames, tokens, specific sensor entity IDs) is considered sensitive and must never appear in committed files.

## Architecture

### Execution Flow
1. Container starts → ASP.NET Core Web API on port 8117
2. Home Assistant automation sends `GET /solarproduction?email=true` at sunset
3. `HaStatisticsClient` — opens a WebSocket to HA, performs auth handshake, fetches today's hourly `change` values for the three configured sensors
4. If `HA_SENSOR_CO2_INTENSITY` is set, `HaStatisticsClient` makes a second WebSocket call to `energy/fossil_energy_consumption` and computes `low_carbon_kwh = grid_import − fossil_import` (matches HA Energy dashboard Sankey)
5. `ChartRenderer` — uses ScottPlot to draw a fixed-Y-axis light-mode bar chart PNG
6. If `email=true`: `EmailReporter.SendDailyReportAsync()` — MailKit SMTP with chart attachment (and optional low-carbon line in the body)
7. Returns daily solar total as plain text

### Key Services

| Service | File | Purpose |
|---------|------|---------|
| `HaStatisticsClient` | `src/SolarAnnounce/Services/HaStatisticsClient.cs` | HA WebSocket statistics client |
| `HaWebSocketTransport` | `src/SolarAnnounce/Services/HaWebSocketTransport.cs` | `ClientWebSocket` wrapper (tests use a fake) |
| `ChartRenderer` | `src/SolarAnnounce/Services/ChartRenderer.cs` | ScottPlot-based daily chart PNG renderer |
| `EmailReporter` | `src/SolarAnnounce/Services/EmailReporter.cs` | MailKit SMTP email with chart attachment |

### NuGet Dependencies
- **ScottPlot** — pure C# chart rendering (no browser)
- **MailKit** — SMTP email
- **Serilog / Serilog.AspNetCore** — structured logging (console sink)

### External Integrations
- **Home Assistant** — WebSocket statistics API (`/api/websocket` + `recorder/statistics_during_period` with `"types": ["change"]`). Requires a recent HA version that supports the `change` statistic type.
- **SMTP relay** — configured email provider for daily reports
