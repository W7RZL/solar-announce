# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Solar-announce is a Dockerized home automation app that monitors a residential Tigo Energy solar system. Each day at sunset it scrapes production data from Tigo's web portal, announces the result via Home Assistant TTS, and emails a daily report with a chart screenshot to family members.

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

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. The `.env` file is gitignored — never commit secrets.

## Architecture

### Execution Flow
1. Container starts → `dotnet SolarAnnounce.dll`
2. Serilog + DI initialization, Playwright browser install
3. Main loop:
   a. `SolarScheduler.WaitForSunsetAsync()` — CoordinateSharp calculates sunset, sleeps until then
   b. `TigoScraper.GetDailyReportAsync()` — Playwright scrapes Tigo portal, returns SolarReport
   c. `HomeAssistantClient.AnnounceSolarProductionAsync()` — TTS via HA REST API
   d. `EmailReporter.SendDailyReportAsync()` — MailKit SMTP with chart attachment
   e. `SolarScheduler.WaitForSunriseAsync()` — sleeps until sunrise
   f. Repeat

### Key Services

| Service | File | Purpose |
|---------|------|---------|
| `TigoScraper` | `src/SolarAnnounce/Services/TigoScraper.cs` | Playwright headless scraper for Tigo portal |
| `HomeAssistantClient` | `src/SolarAnnounce/Services/HomeAssistantClient.cs` | HA REST API for TTS announcements |
| `EmailReporter` | `src/SolarAnnounce/Services/EmailReporter.cs` | MailKit SMTP email with chart attachment |
| `SolarScheduler` | `src/SolarAnnounce/Services/SolarScheduler.cs` | Sunrise/sunset calculation via CoordinateSharp |

### NuGet Dependencies
- **Microsoft.Playwright** — headless browser automation for Tigo portal
- **MailKit** — SMTP email
- **CoordinateSharp** — sunrise/sunset calculation
- **Serilog** — structured logging (console sink, Loki-ready)
- **Microsoft.Extensions.DependencyInjection** — DI container
- **Microsoft.Extensions.Http** — IHttpClientFactory for Home Assistant API

### External Integrations
- **Tigo Energy portal** (smart.tigoenergy.com) — scraped via Playwright
- **Home Assistant** — TTS announcements via REST API
- **iCloud SMTP** — email relay for daily reports
