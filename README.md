# Solar Announce

A Dockerized ASP.NET Core Web API that produces a daily solar report from Home Assistant energy sensors. When triggered via HTTP (typically by a Home Assistant automation at sunset), it fetches today's hourly kWh data from HA's statistics API, renders a bar chart PNG, and optionally emails a daily report with the chart attached. The plain-text response is consumed by a Home Assistant TTS automation.

## Architecture

The service is stateless. Each `GET /solarproduction` request:
1. Opens a WebSocket to Home Assistant's statistics API
2. Requests today's hourly `change` values for the configured solar, grid import, and grid export sensors
3. Renders the three series as a fixed-Y-axis bar chart PNG via ScottPlot
4. Returns the daily solar total as plain text (e.g. `12.71kWh`)
5. If `email=true`, sends the PNG as an email attachment via SMTP

On any upstream failure (HA unreachable, auth rejected, schema error), the endpoint returns `unobtainable.` — a literal string the HA TTS automation is coupled to.

## Requirements

- Home Assistant running a recent release that supports `recorder/statistics_during_period` with `"types": ["change"]`
- Three `total_increasing` energy sensors in HA: solar production, grid import, grid export
- Long-lived access token for an HA user account

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. The `.env` file is gitignored — never commit secrets.

| Variable | Required | Description |
|----------|----------|-------------|
| `DATA_SOURCE` | Yes | `ha` for the Home Assistant path; `tigo` for the legacy Tigo scraper |
| `HA_URL` | When `ha` | Base HTTP URL of your HA instance |
| `HA_TOKEN` | When `ha` | Long-lived access token |
| `HA_SENSOR_SOLAR` | When `ha` | Entity ID of your solar production `total_increasing` sensor |
| `HA_SENSOR_GRID_IMPORT` | When `ha` | Entity ID of your grid import `total_increasing` sensor |
| `HA_SENSOR_GRID_EXPORT` | When `ha` | Entity ID of your grid export `total_increasing` sensor |
| `HA_SENSOR_CO2_INTENSITY` | No | Optional. Entity ID of the fossil-fuel-percentage sensor from a CO₂-signal integration (typically `sensor.electricity_maps_grid_fossil_fuel_percentage`). When set, the daily email includes a `Low-carbon: X.XkWh` line matching HA's Energy dashboard. |
| `TZ` | Yes | IANA timezone (e.g. `America/Los_Angeles`). Used for both process TZ and "today" boundary calculation. |
| `CHART_Y_AXIS_MAX_KWH` | No | Fixed Y-axis max. Default: 8 |
| `CHART_Y_AXIS_MIN_KWH` | No | Fixed Y-axis min. Default: -8 |
| `CHART_WIDTH_PIXELS` | No | Chart PNG width. Default: 1200 |
| `CHART_HEIGHT_PIXELS` | No | Chart PNG height. Default: 500 |
| `TIGO_PORTAL_URL` | When `tigo` | Legacy — scheduled for removal |
| `SMTP_HOST` | Yes | SMTP server hostname |
| `SMTP_PORT` | No | SMTP port (default: 587) |
| `SMTP_USER` | Yes | SMTP username |
| `SMTP_PASSWORD` | Yes | SMTP password / app-specific password |
| `EMAIL_FROM` | Yes | Sender email address |
| `EMAIL_RECIPIENTS` | Yes | Comma-separated recipient email addresses |

## API

The service listens on port 8117.

### `GET /solarproduction`

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `email` | bool | `false` | Send email report with chart attachment |
| `date` | string | _(today)_ | Report for a specific historical day in `YYYY-MM-DD` form (local date). Useful for regenerating a missed report or inspecting a specific day. |
| `focus` | bool | `false` | Tighten the chart's X axis. Left edge becomes one hour before sunrise (first non-zero solar hour minus 1). Right edge becomes the current local hour when `date` is today, or one hour after sunset for historical days. |

**Response:** Plain text. On success: `12.71kWh`. On upstream failure: `unobtainable.`

```bash
# Text only (for HA TTS)
curl http://localhost:8117/solarproduction

# Text + email
curl "http://localhost:8117/solarproduction?email=true"

# Regenerate a specific historical day with a focused chart
curl "http://localhost:8117/solarproduction?email=true&date=2026-04-10&focus=true"
```

## Run

```bash
docker-compose up --build
```

Or for local development:

```bash
dotnet run --project src/SolarAnnounce/SolarAnnounce.csproj
```

## Tests

```bash
dotnet test tests/SolarAnnounce.Tests/
```
