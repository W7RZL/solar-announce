# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Solar-announce is a Dockerized ASP.NET Core Web API that monitors a residential Tigo Energy solar system. When triggered via HTTP, it scrapes production data from Tigo's web portal and optionally emails a daily report with a chart screenshot. Home Assistant handles scheduling (sunset automation) and TTS announcements natively.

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

Scrapes today's solar production from the Tigo portal.

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `email` | bool | `false` | Send email report with chart screenshot |

**Response**: Plain text energy string (e.g. `12.71kWh`)

```bash
# Scrape only
curl http://localhost:8117/solarproduction

# Scrape and email
curl "http://localhost:8117/solarproduction?email=true"
```

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. The `.env` file is gitignored — never commit secrets.

## Architecture

### Execution Flow
1. Container starts → ASP.NET Core Web API on port 8117
2. Home Assistant automation sends `GET /solarproduction?email=true` at sunset
3. `TigoScraper.GetDailyReportAsync()` — Playwright scrapes Tigo portal, returns SolarReport
4. If `email=true`: `EmailReporter.SendDailyReportAsync()` — MailKit SMTP with chart attachment
5. Returns energy string as plain text

### Key Services

| Service | File | Purpose |
|---------|------|---------|
| `TigoScraper` | `src/SolarAnnounce/Services/TigoScraper.cs` | Playwright headless scraper for Tigo portal |
| `EmailReporter` | `src/SolarAnnounce/Services/EmailReporter.cs` | MailKit SMTP email with chart attachment |

### NuGet Dependencies
- **Microsoft.Playwright** — headless browser automation for Tigo portal
- **MailKit** — SMTP email
- **Serilog / Serilog.AspNetCore** — structured logging (console sink)

### External Integrations
- **Tigo Energy portal** (smart.tigoenergy.com) — scraped via Playwright; public share URL uses `/p/{name}/fleet/system/charts/index` path (changed from `/p/{name}/system/charts` in ~2025). The page is a Vue SPA — selectors must wait for Vue to render after `NetworkIdle`.
- **iCloud SMTP** — email relay for daily reports
