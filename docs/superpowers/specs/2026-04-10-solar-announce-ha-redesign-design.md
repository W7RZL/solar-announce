# Solar-Announce: Home Assistant–Sourced Redesign

**Date:** 2026-04-10
**Status:** Approved (pending implementation plan)
**Scope:** Replace the Tigo Energy portal scraper with a Home Assistant statistics client; keep the same HTTP contract; render a better daily chart.

> **Configuration note:** All real values — URLs, tokens, entity IDs, SMTP credentials — live in the gitignored `.env` file. This spec references every configuration value abstractly (e.g., "the HA URL", "the solar production sensor entity ID"). `.env.example` uses generic placeholders only.

---

## 1. Motivation

The current implementation uses Playwright to scrape the Tigo Energy web portal for daily solar production, grabs a screenshot of the portal chart, and emails it. The Tigo portal is a Vue SPA; selector and URL-path changes have already broken the scraper at least once (see `CLAUDE.md` note about the `/fleet/system/charts/index` path move), and every future portal change will continue to break it.

Home Assistant already has the same underlying data — better, in fact — via an existing energy-monitoring integration. Three cumulative (`total_increasing`) energy sensors are available: solar production, grid import, and grid export. HA's long-term statistics engine already pre-aggregates these into hourly buckets for its Energy dashboard.

The redesign makes HA the data source. The service becomes a stateless translator: *HA hourly statistics → chart PNG + plain-text daily total + email*.

## 2. Non-goals and requirements

### Non-goals

- Not pulling from the energy-monitoring hardware directly. HA has the data, handles retention, and offers a documented API; bypassing HA would require a local time-series store and re-implement what HA already does.
- Not changing the HTTP contract. `GET /solarproduction?email=true` still returns plain text (`"12.71kWh"` on success, `"unobtainable."` on any upstream failure). The existing Home Assistant automation must keep working unchanged.
- Not rewriting the email pipeline. MailKit, SMTP configuration, and message-building logic stay as-is.
- Not introducing persistence, caching, retries, circuit breakers, or any kind of scheduler. The service stays stateless and once-a-day-call-driven.
- Not adding new endpoints or broadening the API surface.
- Not changing how Home Assistant performs the TTS announcement.
- **Not supporting ancient HA versions.** The client relies on `recorder/statistics_during_period` with `"types": ["change"]`, which returns per-bucket deltas directly. Supporting HA versions that don't accept `"change"` would require a cumulative-`sum` fallback with anchor-bucket delta math; we deliberately exclude that complexity.

### Runtime requirements

- **Home Assistant with `"types": ["change"]` support** on `recorder/statistics_during_period`. The target deployment runs a recent HA release where this is well-supported. If HA is ever rolled back far enough to reject `"change"`, the client will fail with a schema error and return `"unobtainable."`; re-enabling the older path would be a deliberate extension, not a silent fallback.
- **Long-term statistics enabled** for the three energy sensors (this is HA's default for `total_increasing` energy sensors; nothing to configure).
- **Long-lived access token** for an HA user account with read access to the recorder/statistics API.

## 3. High-level architecture

The service remains a single-endpoint ASP.NET Core Web API on port 8117, container-deployed via `docker-compose`. The only architectural change is the *data-source* dependency: instead of a headless Chromium scraping a Vue SPA, the service opens a WebSocket to Home Assistant's statistics API and receives pre-aggregated hourly kWh buckets.

```
┌─────────────────┐   GET /solarproduction?email=true    ┌─────────────────────────┐
│  Home Assistant │ ────────────────────────────────────▶│   solar-announce :8117  │
│   automation    │                                       │    (ASP.NET Core)       │
└─────────────────┘                                       └──────────┬──────────────┘
                                                                     │
                                                    ┌────────────────┼────────────────┐
                                                    │                │                │
                                                    ▼                ▼                ▼
                                            ┌───────────────┐  ┌───────────┐  ┌───────────┐
                                            │ HaStatistics  │  │  Chart    │  │  Email    │
                                            │    Client     │  │ Renderer  │  │ Reporter  │
                                            │  (WebSocket)  │  │ (ScottPlot│  │ (MailKit) │
                                            └───────┬───────┘  │  → PNG)   │  └─────┬─────┘
                                                    │          └─────┬─────┘        │
                                                    ▼                │              ▼
                                        ┌──────────────────┐         │        ┌──────────┐
                                        │  HA WebSocket    │         │        │   SMTP   │
                                        │  (URL in .env)   │         │        │ (.env)   │
                                        └──────────────────┘         │        └──────────┘
                                                                 (PNG bytes)
```

Three invariant properties:

1. **Stateless.** No database, no cache, no persistent files. Each request is self-contained; the container can be destroyed and recreated with no data loss.
2. **Single HA boundary.** Only `HaStatisticsClient` talks to HA. The chart renderer and email reporter receive materialized data. Chart style changes cannot break HA integration and vice versa.
3. **Existing contract preserved.** `GET /solarproduction?email=true` returns the same plain-text format as today. HA automations are untouched.

**Container image change:** The Playwright-based image is replaced with a plain `aspnet`-runtime image. Chromium and `Microsoft.Playwright` are removed. Expected image-size reduction is several hundred megabytes.

## 4. Components

Four units, each with a single responsibility and a narrow interface.

### 4.1 `IHaStatisticsClient`

The only component that knows about Home Assistant.

```csharp
public interface IHaStatisticsClient
{
    Task<HaStatisticsResult> GetTodaysHourlyStatisticsAsync(
        CancellationToken cancellationToken = default);
}

public record HaStatisticsResult(
    DateOnly LocalDate,
    IReadOnlyList<HourlyBucket> SolarProduction,
    IReadOnlyList<HourlyBucket> GridImport,
    IReadOnlyList<HourlyBucket> GridExport);

public record HourlyBucket(DateTimeOffset HourStart, double Kwh);
```

**Responsibilities:** open a WebSocket to HA at the configured URL, perform the auth handshake with the long-lived token, send a single `recorder/statistics_during_period` request with `"types": ["change"]` covering all three sensors, read the per-bucket `change` kWh values directly from the response, close the socket, return a populated `HaStatisticsResult`.

**Owns:** HA WebSocket protocol knowledge, auth handshake, JSON parsing of HA's statistics schema, local-time-range calculation.

**Depends on:** `HaClientOptions`, `ILogger`. Nothing else.

### 4.2 `IChartRenderer`

Pure data-in, PNG-out.

```csharp
public interface IChartRenderer
{
    byte[] RenderDailyChart(HaStatisticsResult stats, ChartOptions options);
}

public record ChartOptions(
    double YAxisMinKwh,
    double YAxisMaxKwh,
    int WidthPixels,
    int HeightPixels);
```

(Section 6.3 is the canonical definition of the options records — this snippet is illustrative.)

**Responsibilities:** use ScottPlot to draw a 24-hour bar chart. Positive axis shows stacked solar production (orange) and grid import (blue); negative axis shows grid export (purple). Fixed Y-axis bounds from `ChartOptions`. Light-mode theme (white background, dark axes and text) for email rendering. Legend at the bottom. Title in the form `"Solar Production for Friday April 10"`. Returns PNG bytes.

When a bucket value falls outside the fixed Y-axis bounds (e.g., a rare peak solar hour exceeding `YAxisMaxKwh`), the bar is drawn clipped to the bound and a WARNING is logged including the bucket timestamp and value. The renderer never auto-rescales — that would defeat the purpose of the fixed axis.

**Owns:** all visual decisions — colors, fonts, sizing, legend placement, title formatting, axis config, ScottPlot API usage.

**Depends on:** ScottPlot only. No I/O, no clock, no env vars, no HA knowledge. This purity makes the renderer trivially unit-testable.

### 4.3 `IEmailReporter`

Unchanged except for the new report shape.

```csharp
public record SolarReport(string DailyEnergy, DateOnly ReportDate, byte[]? ChartPng);
```

Changes from the current `SolarReport`:
- `ChartScreenshot` renamed to `ChartPng`
- `ReportDate` changes from `DateTime` to `DateOnly` (time-of-day no longer relevant)
- **`HasProduction` is removed.** It existed in the old design as a "did Tigo return anything?" heuristic gating the chart attachment. In the new design the chart is always rendered when we have a successful HA fetch — even a zero-production day (bad weather, outage, system offline) has meaningful grid import/export data worth showing. `EmailReporter.BuildMessage` always attaches the chart PNG when `ChartPng` is non-null.

`EmailReporter.SendDailyReportAsync` stays structurally the same. MailKit, STARTTLS, SMTP env vars, subject format (`"Solar Production for {date:dddd MMMM dd}"`) — all unchanged. Only `BuildMessage` loses its `HasProduction` check.

### 4.4 `Program.cs` — composition root

The endpoint handler becomes a straight-line pipeline:

1. Call `IHaStatisticsClient.GetTodaysHourlyStatisticsAsync`; on exception, log at ERROR and return `"unobtainable."`.
2. Compute `dailyKwh = stats.SolarProduction.Sum(b => b.Kwh)` and format as `"{kwh:F2}kWh"`.
3. Call `IChartRenderer.RenderDailyChart` with the stats and `ChartOptions`.
4. Construct `SolarReport(dailyEnergyText, stats.LocalDate, chartPng)` — `ReportDate` is sourced from `stats.LocalDate` so the local date is computed exactly once, inside the HA client.
5. If `email=true`, call `IEmailReporter.SendDailyReportAsync`; any exception is logged at ERROR but does not affect the response.
6. Return `Results.Text(report.DailyEnergy)`.

DI registration binds each interface to its concrete implementation and binds `HaClientOptions`, `ChartOptions`, and `SmtpOptions` from `IConfiguration` (environment variables). Missing required env vars cause fail-fast startup exceptions, matching the existing `Program.cs` pattern.

### 4.5 Unit-boundary summary

| Unit | Does what | Dependencies |
|---|---|---|
| `HaStatisticsClient` | Fetch today's hourly buckets from HA | `HaClientOptions`, logger |
| `ChartRenderer` | Turn hourly buckets into a PNG | ScottPlot |
| `EmailReporter` | Send a `SolarReport` via SMTP | MailKit, `SmtpOptions` |
| `Program.cs` | Wire DI, expose endpoint | the above |

Each unit can be understood and tested without reading the others.

## 5. Data flow (single request)

End-to-end walkthrough of `GET /solarproduction?email=true`.

### 5.1 Time range calculation

`HaStatisticsClient` computes the "today" window in the configured local timezone. The midnight instant must be derived through the timezone, not by reusing `nowLocal.Offset` — on a DST transition day the current-moment offset and the midnight offset may differ, which would otherwise yield the wrong instant.

```csharp
var tz        = TimeZoneInfo.FindSystemTimeZoneById(options.Timezone);
var utcNow    = DateTimeOffset.UtcNow;
var nowLocal  = TimeZoneInfo.ConvertTime(utcNow, tz);
var localDate = DateOnly.FromDateTime(nowLocal.DateTime);

// Midnight local today — offset comes from the tz at *that* instant,
// not from nowLocal.Offset, to survive DST transitions.
var midnightUnspecified =
    new DateTime(localDate.Year, localDate.Month, localDate.Day, 0, 0, 0, DateTimeKind.Unspecified);
var startUtc = TimeZoneInfo.ConvertTimeToUtc(midnightUnspecified, tz);
var startLocal = new DateTimeOffset(startUtc).ToOffset(tz.GetUtcOffset(startUtc));
var endLocal   = nowLocal;
```

Both `startLocal` and `endLocal` serialize as ISO-8601 with offset. HA's statistics engine is timezone-aware and buckets correctly given those instants.

### 5.2 WebSocket handshake

The client opens a WebSocket to the configured HA WebSocket endpoint using `System.Net.WebSockets.ClientWebSocket`. HA's WS protocol is message-oriented JSON with monotonically increasing `id` fields per request.

```
→ (connect)
← {"type": "auth_required", "ha_version": "..."}
→ {"type": "auth", "access_token": "<from HA_TOKEN env var>"}
← {"type": "auth_ok", "ha_version": "..."}
```

If `auth_invalid` arrives instead of `auth_ok`, the client throws; the outer handler catches and returns `"unobtainable."`.

### 5.3 Statistics request

One request covers all three sensors:

```json
{
  "id": 1,
  "type": "recorder/statistics_during_period",
  "start_time": "<midnight today, local>",
  "end_time":   "<now, local>",
  "statistic_ids": [
    "<solar production sensor entity id>",
    "<grid import sensor entity id>",
    "<grid export sensor entity id>"
  ],
  "period": "hour",
  "types": ["change"]
}
```

HA responds with per-entity arrays of bucket objects. Each object carries `start`, `end`, and `change` fields; `change` is the per-bucket delta in kWh and is used directly — no client-side delta math, no anchor bucket, no cumulative arithmetic. This path requires HA with `recorder/statistics_during_period` support for `"types": ["change"]` (see Section 2 for the supported-version requirement). If a future HA version removes or renames `"change"`, the client fails fast with a schema error and returns `"unobtainable."`; that surfaces the problem immediately rather than silently misreporting.

### 5.4 Response normalization

The client converts the raw response into `HaStatisticsResult` — a record with three `IReadOnlyList<HourlyBucket>`, one per sensor. Each list covers hours 0–23 of today, zero-filled for hours with no data. The WebSocket is closed immediately after parsing.

### 5.5 Daily total and chart render

```csharp
var dailyKwh = stats.SolarProduction.Sum(b => b.Kwh);
var dailyEnergyText = $"{dailyKwh:F2}kWh";
var chartPng = chartRenderer.RenderDailyChart(stats, chartOptions);
```

The renderer:
1. Builds an X-axis with 24 hour labels (`00`–`23`).
2. Builds the positive stack: solar (orange) with grid import (blue) stacked on top.
3. Builds the negative series: grid export (purple) as negative bars.
4. Applies fixed Y bounds from `ChartOptions`.
5. Sets the title to `"Solar Production for {date:dddd MMMM dd}"` — matches the email subject.
6. Places the legend at the bottom: "Solar production · Grid import · Grid export".
7. Exports a PNG at the configured width × height.

### 5.6 Email (conditional)

If `email=true`, `EmailReporter.SendDailyReportAsync(report)` runs its unchanged MailKit pipeline: build MimeMessage, attach the PNG as `solarchart.png`, connect via STARTTLS, authenticate, send, disconnect. Failure is logged but does not affect the HTTP response.

### 5.7 Response

`Results.Text("12.71kWh")` is returned. HA's TTS automation reads the string aloud.

## 6. Configuration

All configuration is environment-variable based. Real values live in the gitignored `.env`. `.env.example` uses placeholder values only.

### 6.1 `.env.example` contract (committed)

```ini
# --- Home Assistant ---
HA_URL=http://YOUR_HOME_ASSISTANT_HOST:8123
HA_TOKEN=YOUR_LONG_LIVED_ACCESS_TOKEN
HA_SENSOR_SOLAR=sensor.your_solar_production_energy
HA_SENSOR_GRID_IMPORT=sensor.your_grid_import_energy
HA_SENSOR_GRID_EXPORT=sensor.your_grid_export_energy

# --- Timezone ---
# Single source of truth: TZ is both the process-level timezone (honored by
# the .NET runtime / tzdata) AND the value the HA client uses for its
# "today" boundary calculation. HaClientOptions.Timezone is populated from TZ
# during DI setup — there is no separate HA_TIMEZONE variable.
TZ=Your/Timezone

# --- Chart bounds (kWh per hour) ---
CHART_Y_AXIS_MAX_KWH=8
CHART_Y_AXIS_MIN_KWH=-8
CHART_WIDTH_PIXELS=1200
CHART_HEIGHT_PIXELS=500

# --- Email (SMTP) ---
SMTP_HOST=your-smtp-host
SMTP_PORT=587
SMTP_USER=your-smtp-user
SMTP_PASSWORD=your-app-specific-password
EMAIL_FROM=your-sender@example.com
EMAIL_RECIPIENTS=user1@example.com,user2@example.com
```

### 6.2 Removed from `.env.example`

- `TIGO_PORTAL_URL` — no longer used after Tigo removal in Phase 5.

### 6.3 Options records bound from configuration

```csharp
public record HaClientOptions(
    string Url, string Token,
    string SolarSensor, string GridImportSensor, string GridExportSensor,
    string Timezone);  // bound from the TZ env var during DI setup

public record ChartOptions(
    double YAxisMinKwh, double YAxisMaxKwh,
    int WidthPixels, int HeightPixels);

public record SmtpOptions(
    string Host, int Port, string User, string Password,
    string FromAddress, string[] Recipients);
```

Each record is validated at startup. Missing required fields throw `InvalidOperationException` with a clear "X is required" message, matching the current `Program.cs` pattern.

### 6.4 Docker considerations

- `TZ` env var is honored by the .NET runtime; the `mcr.microsoft.com/dotnet/aspnet` base image includes tzdata.
- No new Docker networking is required. The service reaches HA via the URL configured in `.env`.

## 7. Error handling

One user-visible error mode: `"unobtainable."` as the plain-text response. HA's automation is coupled to this exact string and must not change.

### 7.1 Error taxonomy

| Failure | Caught by | Log level | Response | Email sent |
|---|---|---|---|---|
| HA WebSocket connect fails (unreachable, DNS, refused) | Endpoint handler | ERROR | `"unobtainable."` | No |
| HA auth rejected | Endpoint handler | ERROR | `"unobtainable."` | No |
| HA returns `success: false` or unknown entity | Endpoint handler | ERROR | `"unobtainable."` | No |
| HA returns empty buckets (called near midnight) | *(not an error)* | INFO | `"0.00kWh"` | Yes (if requested) — empty-bar chart attached |
| Chart renderer throws (bug) | Endpoint handler | ERROR | `"unobtainable."` | No |
| SMTP send fails | Endpoint handler | ERROR | `"{daily kWh}"` *(still returns data)* | No |
| Client cancellation | ASP.NET pipeline | INFO | 499 | No |

### 7.2 Design choices worth naming

1. **Empty result is not a failure.** If called at 00:01 local time, HA has no buckets yet; the service returns `"0.00kWh"` and (if requested) an email with an empty-bar chart attached. The chart is always attached on any successful HA fetch — there is no "zero production, skip the chart" special case (see Section 4.3 on the removal of `HasProduction`).
2. **Email failure never fails the request.** SMTP outages do not affect the HTTP response. HA still gets the daily kWh string and the TTS announcement plays.

### 7.3 What is not implemented

- **No retry logic.** HA is either up or it isn't at sunset; retries would delay the TTS announcement and rarely help.
- **No circuit breaker.** Once-a-day endpoint.
- **No custom exception types.** Standard framework exceptions; the endpoint handler's catch-all is the single error boundary.

### 7.4 Logging

Serilog structured logging stays as-is. Minimum log lines per request: one INFO at request entry ("Solar production requested (email={Email})"), one INFO at success ("Production: {Energy}"), one ERROR per failure with the full exception. WARN lines are emitted only for exceptional render-time conditions (e.g., the chart renderer's clip-and-warn behavior described in Section 4.2).

## 8. Testing strategy

Two layers, both fast and fully isolated.

### 8.1 Unit tests (`tests/SolarAnnounce.Tests/`)

**`HaStatisticsClientTests`** — parses canned HA WebSocket JSON responses against fixtures captured from a real HA instance (redacted of any network-identifying information before commit).

Coverage:
- Happy path: three sensors, full 24 hours of `change` buckets, correctly populated into `HaStatisticsResult`.
- Early-morning edge case: partial day of data (e.g., only hours 0–2 present).
- Empty result: HA returns `{}`; client returns a `HaStatisticsResult` with empty lists (not an error).
- Authentication failure: HA returns `auth_invalid`; client throws with a clear message.
- Protocol error: HA returns `success: false` on the statistics request; client throws with HA's error message.
- Unexpected schema: bucket object missing the `change` field; client throws a schema error (guards against a future HA version renaming the field).
- Entity filtering: response contains sensors the service didn't ask for; extras are ignored without error.

To keep tests hermetic, the WebSocket transport sits behind an internal interface that the tests fake with scripted message sequences. The parsing/normalization logic is exercised directly against JSON fixtures. No real WebSocket server, no real HA.

**`ChartRendererTests`** — deterministic PNG generation.

Coverage:
- Given a canned `HaStatisticsResult`, produces a PNG whose width/height match `ChartOptions`.
- Y-axis bounds from `ChartOptions` are applied to the ScottPlot plot model (probed before `.SavePng`).
- Zero-data case renders a valid PNG with empty bars (no crash).
- Large-value case: a bucket exceeding `YAxisMaxKwh` is clipped to the bound and a warning is logged (test asserts the warning).

Color, legend text, and pixel-level appearance are not asserted — they are ScottPlot's responsibility.

**`EmailReporterTests`** — reuses existing tests, updated only to reflect the `ChartScreenshot → ChartPng` field rename and `DateTime → DateOnly` change. `BuildMessage` remains testable as a pure function.

### 8.2 Manual smoke test

Documented in `README.md`:

```bash
curl -v "http://localhost:8117/solarproduction?email=true"
```

Expected: plain-text kWh response, email in inbox with the chart attached. Run during the side-by-side verification phase.

### 8.3 Explicitly out of scope

- No integration test against a real HA instance (too expensive to maintain; fixtures catch regressions).
- No ScottPlot snapshot or image-diff tests (font antialiasing and minor version bumps would make them flaky).
- No end-to-end email-delivery test (MailKit is trusted; SMTP config is runtime-only).

### 8.4 Test fixtures

HA response fixtures in `tests/SolarAnnounce.Tests/Fixtures/` are captured once from the real HA instance and manually scrubbed of any network-identifying values (hostnames, IPs, actual entity IDs beyond the generic `sensor.solar_production` / `sensor.grid_import` / `sensor.grid_export`) before being committed.

## 9. Migration and rollout plan

The Tigo-based path remains functional throughout development. The new HA path is built alongside it on a feature branch in a git worktree, verified side-by-side, then the Tigo code is deleted in a separate phase.

### 9.1 Phase 1 — Worktree setup

Create a git worktree at a sibling path on a new branch `feature/ha-statistics-source`. The original checkout continues to run the current Tigo-based container while development proceeds. Use the `superpowers:using-git-worktrees` skill.

### 9.2 Phase 2 — Build the new pipeline alongside the old

All work happens inside the worktree. The endpoint handler gains a **temporary** feature-flag env var `DATA_SOURCE=ha|tigo` (default `tigo`) routing to either the old `TigoScraper` or the new `HaStatisticsClient`. Both paths produce a `SolarReport`.

**Implementation steps — code review runs after each step.** "Code review" means dispatching the `superpowers:code-reviewer` subagent with the step's diff and this spec as context. Any issues must be resolved before the next step begins.

1. Add `ScottPlot` NuGet dependency. Leave `Microsoft.Playwright` in place until Phase 5. **→ code review.**
2. Add `HaClientOptions`, `ChartOptions`, `HaStatisticsResult`, `HourlyBucket` models + DI registration. Nothing functional yet. **→ code review.**
3. Implement `HaStatisticsClient` + unit tests. Tests must pass before proceeding. **→ code review.**
4. Implement `ChartRenderer` + unit tests. **→ code review.**
5. Update `SolarReport` (field rename, `DateTime → DateOnly`) and adjust `EmailReporter` + its tests. **→ code review.**
6. Wire the endpoint with the `DATA_SOURCE` feature flag. **→ code review.**
7. Update `Dockerfile` and `docker-compose.yml`: switch to `mcr.microsoft.com/dotnet/aspnet` base image, add `TZ` env var plumbing. **→ code review.**
8. Update `README.md`, `.env.example`, and `CLAUDE.md` to document the new architecture and the temporary `DATA_SOURCE` flag. **→ code review.**

### 9.3 Phase 3 — Side-by-side verification

With both paths live, run manual tests:

1. `DATA_SOURCE=tigo` — verify the old path still works (baseline).
2. `DATA_SOURCE=ha` — verify the new path produces:
   - A kWh string close to what Tigo reports (small drift is expected; the sensors and aggregations differ).
   - An email with the new ScottPlot chart.
   - The chart renders correctly: fixed Y axis, correct colors, correct hour buckets, legible legend.
3. Run both paths on the same day and compare daily totals. If they disagree by more than ~5%, investigate before proceeding.

Verification duration is the user's judgment call — same-day to a week of sunset runs, as confidence warrants.

### 9.4 Phase 4 — Cut over

Default `DATA_SOURCE=ha` in the deployed `.env`. Run for a few days. Tigo code remains dormant in the repo.

### 9.5 Phase 5 — Delete Tigo

A dedicated commit (or small PR) that removes:

1. `TigoScraper.cs`, `ITigoScraper.cs`.
2. `Microsoft.Playwright` NuGet dependency.
3. `TIGO_PORTAL_URL` from `.env.example`.
4. The `DATA_SOURCE` feature flag and its branching code from `Program.cs`.
5. Playwright install scripts from the `Dockerfile` (if any remain after Phase 2 step 7).
6. Any Tigo-specific tests.
7. References to Tigo and the Playwright brittleness caveat from `CLAUDE.md`.

### 9.6 Phase 6 — Merge to main

Single PR from `feature/ha-statistics-source` to `main`.

## 10. Security and privacy

- No sensitive values are committed. The HA URL, long-lived access token, sensor entity IDs, and SMTP credentials live only in `.env` (gitignored).
- `.env.example` uses generic placeholders (`YOUR_HOME_ASSISTANT_HOST`, `YOUR_LONG_LIVED_ACCESS_TOKEN`, `sensor.your_solar_production_energy`, etc.).
- HA response fixtures in the test project are manually scrubbed of network-identifying information before commit.
- PR descriptions, commit messages, and all committed documentation reference configuration values abstractly. Real values never appear in the git history.

## 11. Open questions

None at spec time. If a future HA upgrade or rollback breaks `"types": ["change"]`, the schema error surfaces immediately via `"unobtainable."` and fixing it is a new, scoped change — not an open question on this spec.
