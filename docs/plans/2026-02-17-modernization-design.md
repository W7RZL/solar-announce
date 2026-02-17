# Solar-Announce Modernization Design

**Date**: 2026-02-17

## Summary

Rewrite the solar-announce container from a cobbled-together .NET 3.1 + shell script system into a clean, single-project .NET 10 application. Replace Selenium with Playwright, Alexa with Home Assistant TTS, mutt/msmtp with MailKit, and sunwait with an in-process solar calculator. Extract all secrets into environment variables for public GitHub publishing.

## Decisions Made

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Language/framework | C# / .NET 10 | Already installed, stays in .NET ecosystem |
| Browser automation | Playwright | Auto-wait, built-in element screenshots, no ChromeDriver versioning |
| Announcements | Home Assistant TTS (drop Alexa) | Simpler, already partially implemented |
| Email | MailKit | Native .NET, eliminates mutt/msmtp/postfix from container |
| Scheduling | In-process solar calculator | Eliminates shell script orchestration and sunwait binary |
| Secrets | Environment variables via docker-compose env_file | Consistent with other containers, .env gitignored |
| Logging | Serilog (console sink, Loki-ready) | Structured logging, future Loki integration |
| Architecture | Single project with service classes and DI | Right-sized: not script-like, not over-engineered |

## Project Structure

```
solar-announce/
├── src/
│   └── SolarAnnounce/
│       ├── Program.cs                 # Entry point, DI setup, main loop
│       ├── SolarAnnounce.csproj       # .NET 10 project
│       ├── Services/
│       │   ├── TigoScraper.cs         # Playwright-based Tigo portal scraper
│       │   ├── HomeAssistantClient.cs # HA REST API for TTS announcements
│       │   ├── EmailReporter.cs       # MailKit SMTP email with attachments
│       │   └── SolarScheduler.cs      # Sunrise/sunset calculation and waiting
│       └── Models/
│           └── SolarReport.cs         # Daily report data record
├── Dockerfile                         # Multi-stage build (SDK → runtime)
├── docker-compose.yml
├── .env.example                       # Template with all required env vars
├── .gitignore
└── CLAUDE.md
```

## Environment Variables

| Variable | Purpose |
|----------|---------|
| `TIGO_PORTAL_URL` | Tigo system charts URL |
| `HA_BASE_URL` | Home Assistant API base URL |
| `HA_API_KEY` | Home Assistant bearer token |
| `HA_TTS_ENTITIES` | Comma-separated media player entity IDs |
| `SMTP_HOST` | SMTP server |
| `SMTP_PORT` | SMTP port |
| `SMTP_USER` | SMTP username |
| `SMTP_PASSWORD` | SMTP app password |
| `EMAIL_FROM` | Sender address |
| `EMAIL_RECIPIENTS` | Comma-separated recipient addresses |
| `SOLAR_LATITUDE` | Location latitude |
| `SOLAR_LONGITUDE` | Location longitude |
| `SOLAR_SUNSET_OFFSET` | Degrees below horizon to trigger |

## Application Flow

```
1. Build IConfiguration from environment variables
2. Register services via DI: TigoScraper, HomeAssistantClient, EmailReporter, SolarScheduler
3. Configure Serilog with console sink (JSON structured)
4. Install/verify Playwright Chromium browser
5. Main loop:
   a. SolarScheduler.WaitForSunsetAsync()
   b. TigoScraper.GetDailyReportAsync() → SolarReport
   c. HomeAssistantClient.AnnounceSolarProductionAsync(report)
   d. EmailReporter.SendDailyReportAsync(report)
   e. SolarScheduler.WaitForSunriseAsync()
   f. Repeat
```

## Service Details

### TigoScraper

- Launches Chromium headless via Playwright
- Navigates to TIGO_PORTAL_URL, uses Playwright auto-wait (no Thread.Sleep)
- Checks report date element — if showing yesterday, returns 0kWh
- Uses Playwright `element.ScreenshotAsync()` for chart capture (no System.Drawing crop)
- Extracts kWh text from energy element
- Returns `SolarReport` record
- Disposes browser context after each run

### HomeAssistantClient

- Uses IHttpClientFactory for proper HTTP lifecycle
- Posts to `{HA_BASE_URL}/services/tts/google_cloud_say` with bearer auth
- Iterates through all HA_TTS_ENTITIES
- Varies message based on zero vs non-zero production

### EmailReporter

- Uses MailKit SmtpClient with STARTTLS
- Builds MimeMessage with daily production summary
- Attaches chart PNG if production > 0
- Sends to all EMAIL_RECIPIENTS

### SolarScheduler

- Uses a NuGet solar calculator library for sunrise/sunset at configured lat/lng
- Applies SOLAR_SUNSET_OFFSET angle
- Uses Task.Delay to sleep until target time
- Handles edge case: if sunset already passed today, waits for tomorrow

## Data Model

```csharp
record SolarReport(string DailyEnergy, DateTime ReportDate, byte[]? ChartScreenshot);
```

## Error Handling

- Each step in the main loop wraps in try/catch with Serilog logging
- Scraper failure: log error, skip to sunrise wait (don't crash container)
- HA announcement failure: log, continue to email
- Email failure: log, continue to sunrise wait
- Container runs indefinitely with `restart: unless-stopped`

## Docker

Multi-stage build:
1. **Build stage**: SDK image, `dotnet publish -c Release`
2. **Runtime stage**: Runtime image + Playwright Chromium dependencies

docker-compose.yml loads `.env` via `env_file:` directive.

## Files Removed

These files from the original project are no longer needed:
- `alexa_rc.sh`, `alexa-dotfiles/` — Alexa replaced by HA TTS
- `sunwait` — replaced by in-process solar calculator
- `solar-announce.sh` — replaced by C# main loop
- `msmtprc`, `muttrc`, `mailname`, `postfix/` — replaced by MailKit
- `tigo-scraper/` (old directory) — replaced by `src/SolarAnnounce/`
- `solar-announce.sln` — replaced by new project structure

## NuGet Dependencies

- `Microsoft.Playwright` — browser automation
- `MailKit` — SMTP email
- `Serilog` + `Serilog.Sinks.Console` — structured logging
- `SolarCalculator` or `CoordinateSharp` — sunrise/sunset calculation
- `Microsoft.Extensions.DependencyInjection` — DI container
- `Microsoft.Extensions.Configuration.EnvironmentVariables` — env var config
- `Microsoft.Extensions.Http` — IHttpClientFactory
