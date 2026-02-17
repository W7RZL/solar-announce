# Solar Announce

A Dockerized home automation app that monitors a residential Tigo Energy solar system. Each day at sunset it scrapes production data from the Tigo web portal, announces the result via Home Assistant TTS, and emails a daily report with a chart screenshot.

## Quick Start

```bash
# 1. Copy and fill in your configuration
cp .env.example .env
# Edit .env with your Tigo portal URL, Home Assistant details, SMTP credentials, etc.

# 2. Build and run
docker-compose up --build
```

## Run Modes

Set the `RUN_MODE` environment variable to control execution:

| Mode | Behavior |
|------|----------|
| `normal` (default) | Wait for sunset, scrape → announce → email, wait for sunrise, repeat forever |
| `run-now` | Scrape → announce → email once, then exit |
| `dry-run` | Scrape once, log what would happen (no HA call, no email), then exit |

Both `run-now` and `dry-run` skip the 60-second startup delay and all sunset/sunrise waits.

```bash
# Test scraping without side effects
docker run --rm --env-file .env -e RUN_MODE=dry-run solar-announce

# Run the full pipeline once and exit
docker run --rm --env-file .env -e RUN_MODE=run-now solar-announce

# Normal operation (default)
docker-compose up --build
```

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. The `.env` file is gitignored — never commit secrets.

| Variable | Required | Description |
|----------|----------|-------------|
| `TIGO_PORTAL_URL` | Yes | Public share URL for your Tigo system's charts page |
| `HA_BASE_URL` | Yes | Home Assistant API base URL (e.g. `http://ha:8123/api`) |
| `HA_API_KEY` | Yes | Home Assistant long-lived access token |
| `HA_TTS_ENTITIES` | Yes | Comma-separated media player entity IDs for TTS |
| `SMTP_HOST` | Yes | SMTP server hostname |
| `SMTP_PORT` | No | SMTP port (default: 587) |
| `SMTP_USER` | Yes | SMTP username |
| `SMTP_PASSWORD` | Yes | SMTP password / app-specific password |
| `EMAIL_FROM` | Yes | Sender email address |
| `EMAIL_RECIPIENTS` | Yes | Comma-separated recipient email addresses |
| `SOLAR_LATITUDE` | Yes | Latitude for sunrise/sunset calculation |
| `SOLAR_LONGITUDE` | Yes | Longitude for sunrise/sunset calculation |
| `SOLAR_SUNSET_OFFSET` | No | Hours offset from sunset to trigger scrape (default: -1.5) |
| `RUN_MODE` | No | `normal`, `run-now`, or `dry-run` (default: `normal`) |

## How It Works

1. Container starts and installs Playwright Chromium
2. Waits for sunset (calculated via CoordinateSharp for your location)
3. Scrapes daily production data from the Tigo Energy portal using Playwright
4. Announces the result on Home Assistant media players via TTS
5. Emails a daily report with chart screenshot via SMTP
6. Waits for sunrise, then repeats

## Development

Requires .NET 10 SDK for local development.

```bash
# Build locally
dotnet build src/SolarAnnounce/SolarAnnounce.csproj

# Run tests
dotnet test tests/SolarAnnounce.Tests/
```
