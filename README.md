# Solar Announce

A Dockerized ASP.NET Core Web API that monitors a residential Tigo Energy solar system. When triggered via HTTP (typically by a Home Assistant automation at sunset), it scrapes production data from the Tigo web portal and optionally emails a daily report with a chart screenshot.

## Quick Start

```bash
# 1. Copy and fill in your configuration
cp .env.example .env
# Edit .env with your Tigo portal URL and SMTP credentials

# 2. Build and run
docker-compose up --build
```

## API

The service listens on port 8117.

### `GET /solarproduction`

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `email` | bool | `false` | Send email report with chart screenshot |

Returns plain text energy string (e.g. `12.71kWh`).

```bash
# Scrape only
curl http://localhost:8117/solarproduction

# Scrape and email report
curl "http://localhost:8117/solarproduction?email=true"
```

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. The `.env` file is gitignored — never commit secrets.

| Variable | Required | Description |
|----------|----------|-------------|
| `TIGO_PORTAL_URL` | Yes | Public share URL for your Tigo system's charts page |
| `SMTP_HOST` | Yes | SMTP server hostname |
| `SMTP_PORT` | No | SMTP port (default: 587) |
| `SMTP_USER` | Yes | SMTP username |
| `SMTP_PASSWORD` | Yes | SMTP password / app-specific password |
| `EMAIL_FROM` | Yes | Sender email address |
| `EMAIL_RECIPIENTS` | Yes | Comma-separated recipient email addresses |

## How It Works

1. Home Assistant automation triggers `GET /solarproduction?email=true` at sunset
2. Playwright scrapes daily production data from the Tigo Energy portal
3. Returns the energy value as plain text (HA can use this for TTS)
4. If `email=true`, sends a report with chart screenshot via SMTP

## Development

Requires .NET 10 SDK for local development.

```bash
# Build locally
dotnet build src/SolarAnnounce/SolarAnnounce.csproj

# Run tests
dotnet test tests/SolarAnnounce.Tests/
```
