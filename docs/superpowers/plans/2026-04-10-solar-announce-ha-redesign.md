# Solar-Announce HA Redesign — Implementation Plan

> **For agentic workers:** REQUIRED: Use superpowers:subagent-driven-development (if subagents available) or superpowers:executing-plans to implement this plan. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the Playwright-based Tigo Energy portal scraper with a stateless Home Assistant statistics WebSocket client that produces the same `GET /solarproduction` HTTP contract and a better daily chart.

**Architecture:** Single-endpoint ASP.NET Core Web API (unchanged). A new `HaStatisticsClient` fetches pre-aggregated hourly buckets from HA's WebSocket statistics API. A new `ChartRenderer` uses ScottPlot to draw a fixed-Y-axis light-mode PNG. `EmailReporter` is unchanged except for a model field rename. Implementation is done in a git worktree alongside the existing Tigo code via a `DATA_SOURCE` feature flag, verified side-by-side, then Tigo is deleted.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs, ScottPlot (new), MailKit, Serilog, xUnit, NSubstitute, Docker.

**Spec:** `docs/superpowers/specs/2026-04-10-solar-announce-ha-redesign-design.md` (read this first — the plan assumes you've read it).

**User preferences to honor throughout execution:**
- **Code review after every implementation step.** Dispatch `superpowers:code-reviewer` at every `Code review` checkpoint. Not just at the end. Resolve any issues before proceeding.
- **Never commit sensitive data.** Network info (hostnames, IPs), tokens, and specific HA entity IDs are sensitive. They live only in gitignored `.env`. Committed files — including `.env.example` — use generic placeholders.

---

## File structure

### Files to CREATE

| Path | Responsibility |
|---|---|
| `src/SolarAnnounce/Options/HaClientOptions.cs` | Record: HA URL, token, three sensor IDs, timezone |
| `src/SolarAnnounce/Options/ChartOptions.cs` | Record: Y-axis bounds, pixel dimensions |
| `src/SolarAnnounce/Options/SmtpOptions.cs` | Record: SMTP host/port/creds/recipients (extracted from Program.cs locals) |
| `src/SolarAnnounce/Models/HaStatisticsResult.cs` | Records: `HaStatisticsResult` and `HourlyBucket` |
| `src/SolarAnnounce/Services/IHaStatisticsClient.cs` | Interface: `GetTodaysHourlyStatisticsAsync` |
| `src/SolarAnnounce/Services/IHaWebSocketTransport.cs` | Internal interface for WS send/receive — enables fakeable transport in tests |
| `src/SolarAnnounce/Services/HaWebSocketTransport.cs` | Production `ClientWebSocket` wrapper |
| `src/SolarAnnounce/Services/HaStatisticsClient.cs` | Auth handshake + statistics request + response parsing |
| `src/SolarAnnounce/Services/IChartRenderer.cs` | Interface: `RenderDailyChart` |
| `src/SolarAnnounce/Services/ChartRenderer.cs` | ScottPlot-based PNG renderer |
| `tests/SolarAnnounce.Tests/Services/HaStatisticsClientTests.cs` | Unit tests using a scripted fake transport |
| `tests/SolarAnnounce.Tests/Services/ChartRendererTests.cs` | Unit tests for PNG dimensions + Y bounds + clip warning |
| `tests/SolarAnnounce.Tests/Fixtures/HaResponse_Happy.json` | Canned HA statistics response — full day |
| `tests/SolarAnnounce.Tests/Fixtures/HaResponse_Partial.json` | Canned HA response — early-morning partial day |
| `tests/SolarAnnounce.Tests/Fixtures/HaResponse_Empty.json` | Canned HA response — empty buckets |
| `tests/SolarAnnounce.Tests/Fixtures/HaResponse_MissingChange.json` | Canned HA response — schema violation (missing `change`) |

### Files to MODIFY

| Path | Change |
|---|---|
| `src/SolarAnnounce/SolarAnnounce.csproj` | Add `ScottPlot` NuGet dependency |
| `src/SolarAnnounce/Models/SolarReport.cs` | `ChartScreenshot → ChartPng`, `DateTime → DateOnly`, remove `HasProduction` |
| `src/SolarAnnounce/Services/EmailReporter.cs` | Use `ChartPng`; always attach chart when `ChartPng != null`; drop `HasProduction` check; switch to `SmtpOptions` ctor |
| `src/SolarAnnounce/Program.cs` | Add `DATA_SOURCE` feature flag; wire new DI for `HaClientOptions`/`ChartOptions`/`SmtpOptions`/`IHaStatisticsClient`/`IChartRenderer`; new endpoint pipeline |
| `tests/SolarAnnounce.Tests/Models/SolarReportTests.cs` | Update for new field names, remove `HasProduction` tests |
| `tests/SolarAnnounce.Tests/Services/EmailReporterTests.cs` | Update for new `SolarReport` shape and "always attach" behavior |
| `Dockerfile` | Replace Playwright image with `mcr.microsoft.com/dotnet/aspnet`, drop all Playwright install steps (Task 11) |
| `docker-compose.yml` | Verify `TZ` env plumbing (likely unchanged — `env_file: .env` already handles it) |
| `.env.example` | Add HA + chart env vars; mark `TIGO_PORTAL_URL` for removal in Phase 5 |
| `README.md` | Document new architecture and `DATA_SOURCE` feature flag |
| `CLAUDE.md` | Update project overview, architecture table, external integrations section |

### Files to DELETE (Phase 5 / Task 14)

| Path | Reason |
|---|---|
| `src/SolarAnnounce/Services/TigoScraper.cs` | Tigo scraping removed |
| `src/SolarAnnounce/Services/ITigoScraper.cs` | Tigo scraping removed |

---

## Chunk 1: Foundation — Worktree, NuGet, Options & Models

### Task 1: Create worktree and feature branch

**Files:** none (git operation)

This uses the `superpowers:using-git-worktrees` skill. If subagents available, that skill handles selection of the worktree path. Otherwise use the commands below.

- [ ] **Step 1.1: Verify clean working tree**

```bash
cd /Users/kmills/repos/containers/solar-announce
git status
```

Expected: "nothing to commit, working tree clean" on `main`. If dirty, stop and ask the user.

- [ ] **Step 1.2: Create worktree on a new feature branch**

```bash
git worktree add ../solar-announce-ha -b feature/ha-statistics-source
cd ../solar-announce-ha
```

Expected: new directory `../solar-announce-ha` with full checkout, branch `feature/ha-statistics-source` created off `main`.

- [ ] **Step 1.3: Verify worktree**

```bash
git worktree list
git branch --show-current
```

Expected: both `/Users/kmills/repos/containers/solar-announce` (main) and `/Users/kmills/repos/containers/solar-announce-ha` (feature/ha-statistics-source) shown. Current branch = `feature/ha-statistics-source`.

- [ ] **Step 1.4: Copy .env to worktree**

`.env` is gitignored and won't be in the new worktree. The service won't start without it.

```bash
cp /Users/kmills/repos/containers/solar-announce/.env /Users/kmills/repos/containers/solar-announce-ha/.env
```

Expected: `.env` exists in the worktree with the existing Tigo/SMTP secrets intact.

- [ ] **Step 1.5: Verify existing build still works**

```bash
cd /Users/kmills/repos/containers/solar-announce-ha
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: build succeeds (baseline — before any changes).

- [ ] **Step 1.6: Verify existing tests still pass**

```bash
dotnet test tests/SolarAnnounce.Tests/
```

Expected: all existing tests pass (baseline).

- [ ] **Step 1.7: Code review**

Dispatch `superpowers:code-reviewer` subagent with: (a) the spec at `docs/superpowers/specs/2026-04-10-solar-announce-ha-redesign-design.md`, (b) this plan, (c) a description of the worktree setup. Request confirmation that the branch name matches the spec and the baseline build/test passed. Resolve any issues before Task 2.

---

### Task 2: Add ScottPlot NuGet dependency

**Files:**
- Modify: `src/SolarAnnounce/SolarAnnounce.csproj`

Leave `Microsoft.Playwright` in place — it gets removed in Task 14 (Phase 5).

- [ ] **Step 2.1: Add ScottPlot package reference**

Edit `src/SolarAnnounce/SolarAnnounce.csproj`. In the existing `<ItemGroup>` containing `PackageReference` entries, add one new line (in alphabetical order):

```xml
    <PackageReference Include="Microsoft.Playwright" Version="1.*" />
    <PackageReference Include="MailKit" Version="4.*" />
    <PackageReference Include="ScottPlot" Version="5.*" />
    <PackageReference Include="Serilog" Version="4.*" />
    <PackageReference Include="Serilog.AspNetCore" Version="9.*" />
    <PackageReference Include="Serilog.Sinks.Console" Version="6.*" />
```

- [ ] **Step 2.2: Restore and build**

```bash
dotnet restore src/SolarAnnounce/SolarAnnounce.csproj
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: ScottPlot 5.x restores successfully; build succeeds. (ScottPlot 5 is the current major version as of 2026; it's the ScottPlot.Plot-class-based API.)

- [ ] **Step 2.3: Commit**

```bash
git add src/SolarAnnounce/SolarAnnounce.csproj
git commit -m "feat: add ScottPlot NuGet dependency

Prepares for the HA-sourced chart renderer. Playwright is kept
for now; removed in Phase 5 after side-by-side verification."
```

- [ ] **Step 2.4: Code review**

Dispatch `superpowers:code-reviewer` with the diff and spec Section 4.2 as context. Confirm the version constraint matches the spec's expectations (ScottPlot 5.x major) and no unrelated dependencies were touched.

---

### Task 3: Create options records

**Files:**
- Create: `src/SolarAnnounce/Options/HaClientOptions.cs`
- Create: `src/SolarAnnounce/Options/ChartOptions.cs`
- Create: `src/SolarAnnounce/Options/SmtpOptions.cs`

These are plain data records used by DI. No tests at this step — they're pure data holders; behavior lives in the classes that consume them.

- [ ] **Step 3.1: Create `HaClientOptions.cs`**

```csharp
namespace SolarAnnounce.Options;

/// <summary>
/// Configuration for the Home Assistant statistics client.
/// </summary>
/// <param name="Url">Base HTTP URL of the HA instance (e.g. http://YOUR_HA_HOST:8123).
/// The client converts the scheme to ws/wss and appends /api/websocket.</param>
/// <param name="Token">Long-lived access token for HA.</param>
/// <param name="SolarSensor">Entity ID of the total_increasing solar production energy sensor.</param>
/// <param name="GridImportSensor">Entity ID of the total_increasing grid import energy sensor.</param>
/// <param name="GridExportSensor">Entity ID of the total_increasing grid export energy sensor.</param>
/// <param name="Timezone">IANA timezone ID for computing "today" boundaries.
/// Bound from the TZ env var during DI setup — there is no separate HA_TIMEZONE variable.</param>
public record HaClientOptions(
    string Url,
    string Token,
    string SolarSensor,
    string GridImportSensor,
    string GridExportSensor,
    string Timezone);
```

- [ ] **Step 3.2: Create `ChartOptions.cs`**

```csharp
namespace SolarAnnounce.Options;

/// <summary>
/// Rendering configuration for the daily bar chart. Bounds are in kWh per hour.
/// </summary>
public record ChartOptions(
    double YAxisMinKwh,
    double YAxisMaxKwh,
    int WidthPixels,
    int HeightPixels);
```

- [ ] **Step 3.3: Create `SmtpOptions.cs`**

```csharp
namespace SolarAnnounce.Options;

/// <summary>
/// SMTP configuration for the email reporter. Extracted from Program.cs locals
/// so EmailReporter can take a single options parameter instead of six.
/// </summary>
public record SmtpOptions(
    string Host,
    int Port,
    string User,
    string Password,
    string FromAddress,
    string[] Recipients);
```

- [ ] **Step 3.4: Build**

```bash
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: build succeeds (records compile; no consumers yet).

- [ ] **Step 3.5: Commit**

```bash
git add src/SolarAnnounce/Options/
git commit -m "feat: add options records for HA client, chart, and SMTP

Plain configuration records consumed by DI in Program.cs. No
behavior yet — wiring happens in later tasks."
```

- [ ] **Step 3.6: Code review**

Dispatch `superpowers:code-reviewer` with spec Sections 4 and 6.3 as context. Confirm field names match the spec exactly (case-sensitive) and the three records are each in their own file.

---

### Task 4: Create `HaStatisticsResult` and `HourlyBucket` models

**Files:**
- Create: `src/SolarAnnounce/Models/HaStatisticsResult.cs`

One file, two related records. They travel together through the pipeline and have no independent use.

- [ ] **Step 4.1: Create `HaStatisticsResult.cs`**

```csharp
namespace SolarAnnounce.Models;

/// <summary>
/// Result of a single HA statistics fetch for "today in local time".
/// Each list contains one entry per hour bucket returned by HA, in
/// ascending time order. Empty lists are valid and mean "no data yet".
/// </summary>
public record HaStatisticsResult(
    DateOnly LocalDate,
    IReadOnlyList<HourlyBucket> SolarProduction,
    IReadOnlyList<HourlyBucket> GridImport,
    IReadOnlyList<HourlyBucket> GridExport);

/// <summary>
/// A single hour's kWh value. HourStart is the instant at which the bucket
/// begins, including its local-time offset. Kwh is the per-bucket delta
/// (HA's "change" statistic) — not a cumulative value.
/// </summary>
public record HourlyBucket(DateTimeOffset HourStart, double Kwh);
```

- [ ] **Step 4.2: Build**

```bash
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: build succeeds.

- [ ] **Step 4.3: Commit**

```bash
git add src/SolarAnnounce/Models/HaStatisticsResult.cs
git commit -m "feat: add HaStatisticsResult and HourlyBucket models

Data records for the materialized result of an HA statistics
fetch. Consumed by the chart renderer and endpoint pipeline."
```

- [ ] **Step 4.4: Code review**

Dispatch `superpowers:code-reviewer` with spec Section 4.1 as context. Confirm the records match the spec exactly and that `Kwh` is documented as a per-bucket delta (not cumulative) to prevent future confusion.

---

## Chunk 2: HA Statistics Client

### Task 5: Define `IHaStatisticsClient` and `IHaWebSocketTransport` interfaces

**Files:**
- Create: `src/SolarAnnounce/Services/IHaStatisticsClient.cs`
- Create: `src/SolarAnnounce/Services/IHaWebSocketTransport.cs`

Split design: the high-level client handles the HA protocol (handshake, request shape, response parsing). The transport interface is a thin send/receive abstraction that lets tests script the wire without a real WebSocket.

- [ ] **Step 5.1: Create `IHaStatisticsClient.cs`**

```csharp
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface IHaStatisticsClient
{
    /// <summary>
    /// Fetches today's hourly energy statistics from Home Assistant.
    /// "Today" is computed in the local timezone configured via HaClientOptions.
    /// Throws on any protocol / auth / schema failure. Callers are expected to
    /// catch and map to "unobtainable.".
    /// </summary>
    Task<HaStatisticsResult> GetTodaysHourlyStatisticsAsync(
        CancellationToken cancellationToken = default);
}
```

- [ ] **Step 5.2: Create `IHaWebSocketTransport.cs`**

```csharp
namespace SolarAnnounce.Services;

/// <summary>
/// Minimal WebSocket transport abstraction used by HaStatisticsClient.
/// The production implementation wraps System.Net.WebSockets.ClientWebSocket.
/// Tests provide a fake that scripts message sequences.
///
/// Messages are JSON strings — the transport does not parse them.
/// </summary>
internal interface IHaWebSocketTransport : IAsyncDisposable
{
    Task ConnectAsync(Uri uri, CancellationToken cancellationToken);
    Task SendJsonAsync(string json, CancellationToken cancellationToken);
    Task<string> ReceiveJsonAsync(CancellationToken cancellationToken);
    Task CloseAsync(CancellationToken cancellationToken);
}
```

- [ ] **Step 5.3: Build**

```bash
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: build succeeds.

- [ ] **Step 5.4: Commit**

```bash
git add src/SolarAnnounce/Services/IHaStatisticsClient.cs \
        src/SolarAnnounce/Services/IHaWebSocketTransport.cs
git commit -m "feat: add HA statistics client interfaces

IHaStatisticsClient is the public contract; IHaWebSocketTransport
is an internal abstraction that lets tests script WS messages
without a real socket."
```

- [ ] **Step 5.5: Code review**

Dispatch `superpowers:code-reviewer`. Confirm the split (public client interface vs. internal transport interface) matches spec Section 8.1's hermetic-testing requirement.

---

### Task 6: Test fixtures — canned HA WebSocket responses

**Files:**
- Create: `tests/SolarAnnounce.Tests/Fixtures/HaResponse_Happy.json`
- Create: `tests/SolarAnnounce.Tests/Fixtures/HaResponse_Partial.json`
- Create: `tests/SolarAnnounce.Tests/Fixtures/HaResponse_Empty.json`
- Create: `tests/SolarAnnounce.Tests/Fixtures/HaResponse_MissingChange.json`

These are full WS `result` messages (the third frame after `auth_required`/`auth_ok`). Entity IDs use generic placeholders — sensitive entity IDs never get committed. Test code substitutes the real entity IDs at runtime from `HaClientOptions`.

**All four fixtures must use the same placeholder entity IDs:**
- `sensor.solar_production_energy`
- `sensor.grid_import_energy`
- `sensor.grid_export_energy`

- [ ] **Step 6.1: Create `HaResponse_Happy.json`**

```json
{
  "id": 1,
  "type": "result",
  "success": true,
  "result": {
    "sensor.solar_production_energy": [
      {"start": "2026-04-10T00:00:00-07:00", "end": "2026-04-10T01:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T01:00:00-07:00", "end": "2026-04-10T02:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T02:00:00-07:00", "end": "2026-04-10T03:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T03:00:00-07:00", "end": "2026-04-10T04:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T04:00:00-07:00", "end": "2026-04-10T05:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T05:00:00-07:00", "end": "2026-04-10T06:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T06:00:00-07:00", "end": "2026-04-10T07:00:00-07:00", "change": 0.05},
      {"start": "2026-04-10T07:00:00-07:00", "end": "2026-04-10T08:00:00-07:00", "change": 0.32},
      {"start": "2026-04-10T08:00:00-07:00", "end": "2026-04-10T09:00:00-07:00", "change": 1.45},
      {"start": "2026-04-10T09:00:00-07:00", "end": "2026-04-10T10:00:00-07:00", "change": 2.72},
      {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 3.90},
      {"start": "2026-04-10T11:00:00-07:00", "end": "2026-04-10T12:00:00-07:00", "change": 4.15},
      {"start": "2026-04-10T12:00:00-07:00", "end": "2026-04-10T13:00:00-07:00", "change": 4.02},
      {"start": "2026-04-10T13:00:00-07:00", "end": "2026-04-10T14:00:00-07:00", "change": 3.55},
      {"start": "2026-04-10T14:00:00-07:00", "end": "2026-04-10T15:00:00-07:00", "change": 2.80},
      {"start": "2026-04-10T15:00:00-07:00", "end": "2026-04-10T16:00:00-07:00", "change": 1.95},
      {"start": "2026-04-10T16:00:00-07:00", "end": "2026-04-10T17:00:00-07:00", "change": 1.10},
      {"start": "2026-04-10T17:00:00-07:00", "end": "2026-04-10T18:00:00-07:00", "change": 0.45},
      {"start": "2026-04-10T18:00:00-07:00", "end": "2026-04-10T19:00:00-07:00", "change": 0.08},
      {"start": "2026-04-10T19:00:00-07:00", "end": "2026-04-10T20:00:00-07:00", "change": 0.0}
    ],
    "sensor.grid_import_energy": [
      {"start": "2026-04-10T00:00:00-07:00", "end": "2026-04-10T01:00:00-07:00", "change": 0.55},
      {"start": "2026-04-10T01:00:00-07:00", "end": "2026-04-10T02:00:00-07:00", "change": 0.48},
      {"start": "2026-04-10T02:00:00-07:00", "end": "2026-04-10T03:00:00-07:00", "change": 0.50},
      {"start": "2026-04-10T03:00:00-07:00", "end": "2026-04-10T04:00:00-07:00", "change": 0.52},
      {"start": "2026-04-10T04:00:00-07:00", "end": "2026-04-10T05:00:00-07:00", "change": 0.95},
      {"start": "2026-04-10T05:00:00-07:00", "end": "2026-04-10T06:00:00-07:00", "change": 1.05},
      {"start": "2026-04-10T06:00:00-07:00", "end": "2026-04-10T07:00:00-07:00", "change": 1.20},
      {"start": "2026-04-10T07:00:00-07:00", "end": "2026-04-10T08:00:00-07:00", "change": 1.50},
      {"start": "2026-04-10T08:00:00-07:00", "end": "2026-04-10T09:00:00-07:00", "change": 0.80},
      {"start": "2026-04-10T09:00:00-07:00", "end": "2026-04-10T10:00:00-07:00", "change": 0.30},
      {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 0.15},
      {"start": "2026-04-10T11:00:00-07:00", "end": "2026-04-10T12:00:00-07:00", "change": 0.05},
      {"start": "2026-04-10T12:00:00-07:00", "end": "2026-04-10T13:00:00-07:00", "change": 0.05},
      {"start": "2026-04-10T13:00:00-07:00", "end": "2026-04-10T14:00:00-07:00", "change": 0.10},
      {"start": "2026-04-10T14:00:00-07:00", "end": "2026-04-10T15:00:00-07:00", "change": 0.25},
      {"start": "2026-04-10T15:00:00-07:00", "end": "2026-04-10T16:00:00-07:00", "change": 0.40},
      {"start": "2026-04-10T16:00:00-07:00", "end": "2026-04-10T17:00:00-07:00", "change": 0.70},
      {"start": "2026-04-10T17:00:00-07:00", "end": "2026-04-10T18:00:00-07:00", "change": 1.15},
      {"start": "2026-04-10T18:00:00-07:00", "end": "2026-04-10T19:00:00-07:00", "change": 1.40},
      {"start": "2026-04-10T19:00:00-07:00", "end": "2026-04-10T20:00:00-07:00", "change": 1.20}
    ],
    "sensor.grid_export_energy": [
      {"start": "2026-04-10T00:00:00-07:00", "end": "2026-04-10T01:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T01:00:00-07:00", "end": "2026-04-10T02:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T02:00:00-07:00", "end": "2026-04-10T03:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T03:00:00-07:00", "end": "2026-04-10T04:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T04:00:00-07:00", "end": "2026-04-10T05:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T05:00:00-07:00", "end": "2026-04-10T06:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T06:00:00-07:00", "end": "2026-04-10T07:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T07:00:00-07:00", "end": "2026-04-10T08:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T08:00:00-07:00", "end": "2026-04-10T09:00:00-07:00", "change": 0.40},
      {"start": "2026-04-10T09:00:00-07:00", "end": "2026-04-10T10:00:00-07:00", "change": 1.75},
      {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 2.95},
      {"start": "2026-04-10T11:00:00-07:00", "end": "2026-04-10T12:00:00-07:00", "change": 3.10},
      {"start": "2026-04-10T12:00:00-07:00", "end": "2026-04-10T13:00:00-07:00", "change": 2.90},
      {"start": "2026-04-10T13:00:00-07:00", "end": "2026-04-10T14:00:00-07:00", "change": 2.50},
      {"start": "2026-04-10T14:00:00-07:00", "end": "2026-04-10T15:00:00-07:00", "change": 1.90},
      {"start": "2026-04-10T15:00:00-07:00", "end": "2026-04-10T16:00:00-07:00", "change": 1.20},
      {"start": "2026-04-10T16:00:00-07:00", "end": "2026-04-10T17:00:00-07:00", "change": 0.30},
      {"start": "2026-04-10T17:00:00-07:00", "end": "2026-04-10T18:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T18:00:00-07:00", "end": "2026-04-10T19:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T19:00:00-07:00", "end": "2026-04-10T20:00:00-07:00", "change": 0.0}
    ]
  }
}
```

Daily solar total for this fixture: 0.05 + 0.32 + 1.45 + 2.72 + 3.90 + 4.15 + 4.02 + 3.55 + 2.80 + 1.95 + 1.10 + 0.45 + 0.08 = **26.54 kWh**. Tests will assert against this exact number.

- [ ] **Step 6.2: Create `HaResponse_Partial.json`**

Short three-hour response — simulates being called at 02:30 AM:

```json
{
  "id": 1,
  "type": "result",
  "success": true,
  "result": {
    "sensor.solar_production_energy": [
      {"start": "2026-04-10T00:00:00-07:00", "end": "2026-04-10T01:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T01:00:00-07:00", "end": "2026-04-10T02:00:00-07:00", "change": 0.0}
    ],
    "sensor.grid_import_energy": [
      {"start": "2026-04-10T00:00:00-07:00", "end": "2026-04-10T01:00:00-07:00", "change": 0.55},
      {"start": "2026-04-10T01:00:00-07:00", "end": "2026-04-10T02:00:00-07:00", "change": 0.48}
    ],
    "sensor.grid_export_energy": [
      {"start": "2026-04-10T00:00:00-07:00", "end": "2026-04-10T01:00:00-07:00", "change": 0.0},
      {"start": "2026-04-10T01:00:00-07:00", "end": "2026-04-10T02:00:00-07:00", "change": 0.0}
    ]
  }
}
```

- [ ] **Step 6.3: Create `HaResponse_Empty.json`**

Empty result map — simulates being called at 00:01 AM before any bucket has been computed:

```json
{
  "id": 1,
  "type": "result",
  "success": true,
  "result": {}
}
```

- [ ] **Step 6.4: Create `HaResponse_MissingChange.json`**

Schema-violation fixture: a bucket is missing the `change` field. Simulates a hypothetical future HA version that removes or renames `change`.

```json
{
  "id": 1,
  "type": "result",
  "success": true,
  "result": {
    "sensor.solar_production_energy": [
      {"start": "2026-04-10T08:00:00-07:00", "end": "2026-04-10T09:00:00-07:00"}
    ],
    "sensor.grid_import_energy": [],
    "sensor.grid_export_energy": []
  }
}
```

- [ ] **Step 6.5: Wire fixtures into the test project as embedded resources**

Edit `tests/SolarAnnounce.Tests/SolarAnnounce.Tests.csproj`. Inside the `<Project>` element, add a new `<ItemGroup>` (after the existing `ProjectReference` ItemGroup):

```xml
  <ItemGroup>
    <EmbeddedResource Include="Fixtures\*.json" />
  </ItemGroup>
```

- [ ] **Step 6.6: Build test project**

```bash
dotnet build tests/SolarAnnounce.Tests/SolarAnnounce.Tests.csproj
```

Expected: build succeeds; no tests run yet.

- [ ] **Step 6.7: Commit**

```bash
git add tests/SolarAnnounce.Tests/Fixtures/ \
        tests/SolarAnnounce.Tests/SolarAnnounce.Tests.csproj
git commit -m "test: add HA statistics response fixtures

Four canned HA WebSocket result messages: full day, partial day,
empty, and missing-change schema violation. Fixtures use generic
placeholder entity IDs; tests substitute real IDs at runtime.
Registered as embedded resources for test discovery."
```

- [ ] **Step 6.8: Code review**

Dispatch `superpowers:code-reviewer`. Confirm (a) all four fixtures use the same generic placeholder entity IDs, (b) no real hostnames/IPs/tokens leak, (c) the happy-path fixture's expected daily total (26.54 kWh) is correctly computed.

---

### Task 7: Production `HaWebSocketTransport` implementation

**Files:**
- Create: `src/SolarAnnounce/Services/HaWebSocketTransport.cs`

No tests — this is a thin wrapper around `ClientWebSocket`. It gets exercised end-to-end in Phase 3 side-by-side testing. The parsing/handshake logic that needs unit coverage lives in `HaStatisticsClient`, which can be tested against a fake transport.

- [ ] **Step 7.1: Create `HaWebSocketTransport.cs`**

```csharp
using System.Net.WebSockets;
using System.Text;

namespace SolarAnnounce.Services;

/// <summary>
/// Production IHaWebSocketTransport implementation backed by
/// System.Net.WebSockets.ClientWebSocket. Handles message framing
/// (assumes each JSON message arrives in a single text frame — HA's
/// WS messages are always well under the default 4KB buffer for the
/// sizes we request).
/// </summary>
internal sealed class HaWebSocketTransport : IHaWebSocketTransport
{
    private readonly ClientWebSocket _socket = new();
    private readonly byte[] _receiveBuffer = new byte[64 * 1024];

    public async Task ConnectAsync(Uri uri, CancellationToken cancellationToken)
    {
        await _socket.ConnectAsync(uri, cancellationToken);
    }

    public async Task SendJsonAsync(string json, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await _socket.SendAsync(
            new ArraySegment<byte>(bytes),
            WebSocketMessageType.Text,
            endOfMessage: true,
            cancellationToken);
    }

    public async Task<string> ReceiveJsonAsync(CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(
                new ArraySegment<byte>(_receiveBuffer),
                cancellationToken);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException(
                    $"HA closed the WebSocket: {result.CloseStatus} {result.CloseStatusDescription}");
            }

            ms.Write(_receiveBuffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (_socket.State == WebSocketState.Open)
        {
            await _socket.CloseAsync(
                WebSocketCloseStatus.NormalClosure,
                statusDescription: null,
                cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await _socket.CloseAsync(
                    WebSocketCloseStatus.NormalClosure,
                    statusDescription: null,
                    CancellationToken.None);
            }
        }
        catch
        {
            // Swallow — disposing is best-effort.
        }

        _socket.Dispose();
    }
}
```

- [ ] **Step 7.2: Build**

```bash
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: build succeeds.

- [ ] **Step 7.3: Commit**

```bash
git add src/SolarAnnounce/Services/HaWebSocketTransport.cs
git commit -m "feat: add production HaWebSocketTransport

Thin ClientWebSocket wrapper providing the IHaWebSocketTransport
abstraction used by HaStatisticsClient. Tests use a fake transport
rather than this class."
```

- [ ] **Step 7.4: Code review**

Dispatch `superpowers:code-reviewer`. Confirm buffer sizing is reasonable (64 KB is plenty for HA's statistics responses — a full day × three sensors × ~200 bytes per bucket ≈ 15 KB), disposal is safe, and the transport doesn't leak WebSocket handles on exceptions.

---

### Task 8: Implement `HaStatisticsClient` — handshake and happy path

This is the biggest task in the plan. It's TDD all the way down: write the test, run it, implement minimally, run it again, commit.

**Files:**
- Create: `src/SolarAnnounce/Services/HaStatisticsClient.cs`
- Create: `tests/SolarAnnounce.Tests/Services/HaStatisticsClientTests.cs`

The tests use a fake `IHaWebSocketTransport` that scripts a sequence of expected sends and responses. Tests verify (1) the correct JSON is sent and (2) the parsed result matches the fixture.

- [ ] **Step 8.1: Write the `FakeHaWebSocketTransport` test helper**

Create `tests/SolarAnnounce.Tests/Services/HaStatisticsClientTests.cs` with the helper and a single happy-path test:

```csharp
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using SolarAnnounce.Models;
using SolarAnnounce.Options;
using SolarAnnounce.Services;
using Xunit;

namespace SolarAnnounce.Tests.Services;

public class HaStatisticsClientTests
{
    /// <summary>
    /// Scripted fake transport. Each call to SendJsonAsync / ReceiveJsonAsync
    /// advances through _script in order. Test asserts the sends match
    /// expectations and injects canned receives.
    /// </summary>
    private sealed class FakeHaWebSocketTransport : IHaWebSocketTransport
    {
        private readonly Queue<ScriptEntry> _script;
        public Uri? ConnectedTo { get; private set; }
        public bool Closed { get; private set; }

        public FakeHaWebSocketTransport(IEnumerable<ScriptEntry> script) =>
            _script = new Queue<ScriptEntry>(script);

        public Task ConnectAsync(Uri uri, CancellationToken ct)
        {
            ConnectedTo = uri;
            return Task.CompletedTask;
        }

        public Task SendJsonAsync(string json, CancellationToken ct)
        {
            var next = _script.Dequeue();
            if (next is not ScriptEntry.ExpectSend es)
                throw new InvalidOperationException($"Unexpected send: {json}");
            es.Verifier(json);
            return Task.CompletedTask;
        }

        public Task<string> ReceiveJsonAsync(CancellationToken ct)
        {
            var next = _script.Dequeue();
            if (next is not ScriptEntry.InjectReceive ir)
                throw new InvalidOperationException("Unexpected receive call");
            return Task.FromResult(ir.Json);
        }

        public Task CloseAsync(CancellationToken ct)
        {
            Closed = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private abstract record ScriptEntry
    {
        public sealed record ExpectSend(Action<string> Verifier) : ScriptEntry;
        public sealed record InjectReceive(string Json) : ScriptEntry;
    }

    private static string LoadFixture(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        var resourceName = asm.GetManifestResourceNames()
            .Single(n => n.EndsWith($"Fixtures.{name}", StringComparison.Ordinal));
        using var stream = asm.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static HaClientOptions TestOptions() => new(
        Url: "http://test-ha:8123",
        Token: "test-token",
        SolarSensor: "sensor.solar_production_energy",
        GridImportSensor: "sensor.grid_import_energy",
        GridExportSensor: "sensor.grid_export_energy",
        Timezone: "America/Los_Angeles");

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_HappyPath_ReturnsPopulatedResult()
    {
        // Arrange: scripted transport — auth_required → auth → auth_ok → request → result
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\",\"ha_version\":\"2026.3.3\"}"),
            new ScriptEntry.ExpectSend(json =>
            {
                var obj = JsonNode.Parse(json)!.AsObject();
                Assert.Equal("auth", (string?)obj["type"]);
                Assert.Equal("test-token", (string?)obj["access_token"]);
            }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\",\"ha_version\":\"2026.3.3\"}"),
            new ScriptEntry.ExpectSend(json =>
            {
                var obj = JsonNode.Parse(json)!.AsObject();
                Assert.Equal("recorder/statistics_during_period", (string?)obj["type"]);
                Assert.Equal("hour", (string?)obj["period"]);
                var types = obj["types"]!.AsArray();
                Assert.Single(types);
                Assert.Equal("change", (string?)types[0]);
                var ids = obj["statistic_ids"]!.AsArray();
                Assert.Equal(3, ids.Count);
            }),
            new ScriptEntry.InjectReceive(LoadFixture("HaResponse_Happy.json")),
        };
        var transport = new FakeHaWebSocketTransport(script);
        var client = new HaStatisticsClient(
            () => transport,
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        // Act
        var result = await client.GetTodaysHourlyStatisticsAsync();

        // Assert
        Assert.Equal(20, result.SolarProduction.Count);
        Assert.Equal(20, result.GridImport.Count);
        Assert.Equal(20, result.GridExport.Count);
        // Daily total from the Happy fixture = 26.54
        var dailyTotal = result.SolarProduction.Sum(b => b.Kwh);
        Assert.Equal(26.54, dailyTotal, precision: 2);
        Assert.True(transport.Closed, "Client should close the transport after use");
    }
}
```

(Note: `NullLogger<T>.Instance` requires `using Microsoft.Extensions.Logging.Abstractions;` — include it at the top of the test file.)

- [ ] **Step 8.2: Run the test to verify it fails with "HaStatisticsClient does not exist"**

```bash
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~HaStatisticsClientTests.GetTodaysHourlyStatisticsAsync_HappyPath"
```

Expected: compile error — `HaStatisticsClient` type not found.

- [ ] **Step 8.3: Create `HaStatisticsClient.cs` with the minimal implementation that makes the test pass**

```csharp
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public sealed class HaStatisticsClient : IHaStatisticsClient
{
    private readonly Func<IHaWebSocketTransport> _transportFactory;
    private readonly HaClientOptions _options;
    private readonly ILogger<HaStatisticsClient> _logger;

    // Production ctor — uses the real transport.
    public HaStatisticsClient(HaClientOptions options, ILogger<HaStatisticsClient> logger)
        : this(() => new HaWebSocketTransport(), options, logger)
    {
    }

    // Test ctor — lets tests inject a fake transport.
    internal HaStatisticsClient(
        Func<IHaWebSocketTransport> transportFactory,
        HaClientOptions options,
        ILogger<HaStatisticsClient> logger)
    {
        _transportFactory = transportFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<HaStatisticsResult> GetTodaysHourlyStatisticsAsync(
        CancellationToken cancellationToken = default)
    {
        var (startLocal, endLocal, localDate) = ComputeTodayWindow(_options.Timezone);

        var wsUri = BuildWebSocketUri(_options.Url);
        await using var transport = _transportFactory();
        await transport.ConnectAsync(wsUri, cancellationToken);

        // 1. auth_required
        var authRequired = await transport.ReceiveJsonAsync(cancellationToken);
        EnsureType(authRequired, "auth_required");

        // 2. send auth
        var authMsg = JsonSerializer.Serialize(new
        {
            type = "auth",
            access_token = _options.Token,
        });
        await transport.SendJsonAsync(authMsg, cancellationToken);

        // 3. auth_ok
        var authResult = await transport.ReceiveJsonAsync(cancellationToken);
        EnsureType(authResult, "auth_ok");

        // 4. statistics_during_period request
        var request = JsonSerializer.Serialize(new
        {
            id = 1,
            type = "recorder/statistics_during_period",
            start_time = startLocal.ToString("o"),
            end_time = endLocal.ToString("o"),
            statistic_ids = new[]
            {
                _options.SolarSensor,
                _options.GridImportSensor,
                _options.GridExportSensor,
            },
            period = "hour",
            types = new[] { "change" },
        });
        await transport.SendJsonAsync(request, cancellationToken);

        // 5. result
        var resultJson = await transport.ReceiveJsonAsync(cancellationToken);
        var result = ParseStatisticsResult(resultJson, localDate);

        await transport.CloseAsync(cancellationToken);
        return result;
    }

    private static (DateTimeOffset startLocal, DateTimeOffset endLocal, DateOnly localDate)
        ComputeTodayWindow(string timezone)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var utcNow = DateTimeOffset.UtcNow;
        var nowLocal = TimeZoneInfo.ConvertTime(utcNow, tz);
        var localDate = DateOnly.FromDateTime(nowLocal.DateTime);

        // Midnight local today — derive the offset through the tz at that
        // instant, not via nowLocal.Offset, so DST transition days stay correct.
        var midnightUnspecified = new DateTime(
            localDate.Year, localDate.Month, localDate.Day,
            0, 0, 0, DateTimeKind.Unspecified);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(midnightUnspecified, tz);
        var startOffset = tz.GetUtcOffset(startUtc);
        var startLocal = new DateTimeOffset(startUtc).ToOffset(startOffset);

        return (startLocal, nowLocal, localDate);
    }

    private static Uri BuildWebSocketUri(string httpUrl)
    {
        var u = new Uri(httpUrl);
        var scheme = u.Scheme == "https" ? "wss" : "ws";
        return new Uri($"{scheme}://{u.Host}:{u.Port}/api/websocket");
    }

    private static void EnsureType(string json, string expected)
    {
        var node = JsonNode.Parse(json)
            ?? throw new InvalidOperationException("Empty HA response");
        var type = (string?)node["type"];
        if (type != expected)
            throw new InvalidOperationException(
                $"Expected HA message type '{expected}', got '{type}'");
    }

    private HaStatisticsResult ParseStatisticsResult(string json, DateOnly localDate)
    {
        var root = JsonNode.Parse(json)!.AsObject();

        var success = (bool?)root["success"] ?? false;
        if (!success)
        {
            var error = (string?)root["error"]?["message"] ?? "unknown error";
            throw new InvalidOperationException($"HA statistics request failed: {error}");
        }

        var result = root["result"]?.AsObject();
        if (result is null)
            throw new InvalidOperationException("HA response missing 'result' field");

        return new HaStatisticsResult(
            LocalDate: localDate,
            SolarProduction: ParseBuckets(result, _options.SolarSensor),
            GridImport: ParseBuckets(result, _options.GridImportSensor),
            GridExport: ParseBuckets(result, _options.GridExportSensor));
    }

    private static IReadOnlyList<HourlyBucket> ParseBuckets(JsonObject result, string sensorId)
    {
        if (!result.TryGetPropertyValue(sensorId, out var node) || node is null)
            return Array.Empty<HourlyBucket>();

        var list = new List<HourlyBucket>();
        foreach (var item in node.AsArray())
        {
            var obj = item!.AsObject();
            var startStr = (string?)obj["start"]
                ?? throw new InvalidOperationException(
                    $"HA bucket for {sensorId} missing 'start' field");
            if (!obj.TryGetPropertyValue("change", out var changeNode) || changeNode is null)
                throw new InvalidOperationException(
                    $"HA bucket for {sensorId} missing 'change' field — " +
                    $"verify the HA version supports \"types\": [\"change\"]");
            var kwh = (double)changeNode!;
            var hourStart = DateTimeOffset.Parse(startStr);
            list.Add(new HourlyBucket(hourStart, kwh));
        }
        return list;
    }
}
```

- [ ] **Step 8.4: Run the test and verify it passes**

```bash
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~HaStatisticsClientTests.GetTodaysHourlyStatisticsAsync_HappyPath"
```

Expected: 1 passed.

- [ ] **Step 8.5: Commit**

```bash
git add src/SolarAnnounce/Services/HaStatisticsClient.cs \
        tests/SolarAnnounce.Tests/Services/HaStatisticsClientTests.cs
git commit -m "feat: add HaStatisticsClient happy-path implementation

Opens a WebSocket to HA, performs the auth handshake, requests
recorder/statistics_during_period with types=['change'], and
parses the per-bucket delta kWh values into HaStatisticsResult.
Happy-path test covers the auth handshake, request shape, and
response parsing against a canned 20-bucket fixture."
```

- [ ] **Step 8.6: Code review**

Dispatch `superpowers:code-reviewer` with the diff and spec Sections 4.1, 5.1, 5.2, 5.3 as context. Confirm:
- The midnight calculation is DST-safe (not using `nowLocal.Offset`)
- The URL scheme flip is correct (http→ws, https→wss)
- The `change`-only type list matches the spec
- Every failure path throws rather than returning silent defaults

---

### Task 9: Extend `HaStatisticsClient` with error-path and edge-case tests

Add the remaining coverage from spec Section 8.1. No implementation changes expected — the client already handles these — but the tests lock the behavior in.

**Files:**
- Modify: `tests/SolarAnnounce.Tests/Services/HaStatisticsClientTests.cs`

- [ ] **Step 9.1: Add `PartialDay_ReturnsOnlyAvailableBuckets` test**

```csharp
[Fact]
public async Task GetTodaysHourlyStatisticsAsync_PartialDay_ReturnsOnlyAvailableBuckets()
{
    var script = new List<ScriptEntry>
    {
        new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive(LoadFixture("HaResponse_Partial.json")),
    };
    var client = new HaStatisticsClient(
        () => new FakeHaWebSocketTransport(script),
        TestOptions(),
        NullLogger<HaStatisticsClient>.Instance);

    var result = await client.GetTodaysHourlyStatisticsAsync();

    Assert.Equal(2, result.SolarProduction.Count);
    Assert.Equal(2, result.GridImport.Count);
    Assert.Equal(2, result.GridExport.Count);
    Assert.Equal(0.0, result.SolarProduction.Sum(b => b.Kwh));
}
```

- [ ] **Step 9.2: Add `EmptyResult_ReturnsEmptyLists` test**

```csharp
[Fact]
public async Task GetTodaysHourlyStatisticsAsync_EmptyResult_ReturnsEmptyLists()
{
    var script = new List<ScriptEntry>
    {
        new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive(LoadFixture("HaResponse_Empty.json")),
    };
    var client = new HaStatisticsClient(
        () => new FakeHaWebSocketTransport(script),
        TestOptions(),
        NullLogger<HaStatisticsClient>.Instance);

    var result = await client.GetTodaysHourlyStatisticsAsync();

    Assert.Empty(result.SolarProduction);
    Assert.Empty(result.GridImport);
    Assert.Empty(result.GridExport);
}
```

- [ ] **Step 9.3: Add `AuthInvalid_Throws` test**

```csharp
[Fact]
public async Task GetTodaysHourlyStatisticsAsync_AuthInvalid_Throws()
{
    var script = new List<ScriptEntry>
    {
        new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive("{\"type\":\"auth_invalid\",\"message\":\"Invalid access token\"}"),
    };
    var client = new HaStatisticsClient(
        () => new FakeHaWebSocketTransport(script),
        TestOptions(),
        NullLogger<HaStatisticsClient>.Instance);

    var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
        client.GetTodaysHourlyStatisticsAsync());
    Assert.Contains("auth_ok", ex.Message);
}
```

- [ ] **Step 9.4: Add `ResultFailure_Throws` test**

```csharp
[Fact]
public async Task GetTodaysHourlyStatisticsAsync_ResultFailure_Throws()
{
    var script = new List<ScriptEntry>
    {
        new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive(
            "{\"id\":1,\"type\":\"result\",\"success\":false,\"error\":{\"message\":\"unknown entity\"}}"),
    };
    var client = new HaStatisticsClient(
        () => new FakeHaWebSocketTransport(script),
        TestOptions(),
        NullLogger<HaStatisticsClient>.Instance);

    var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
        client.GetTodaysHourlyStatisticsAsync());
    Assert.Contains("unknown entity", ex.Message);
}
```

- [ ] **Step 9.5: Add `MissingChangeField_Throws` test**

```csharp
[Fact]
public async Task GetTodaysHourlyStatisticsAsync_MissingChangeField_Throws()
{
    var script = new List<ScriptEntry>
    {
        new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive(LoadFixture("HaResponse_MissingChange.json")),
    };
    var client = new HaStatisticsClient(
        () => new FakeHaWebSocketTransport(script),
        TestOptions(),
        NullLogger<HaStatisticsClient>.Instance);

    var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
        client.GetTodaysHourlyStatisticsAsync());
    Assert.Contains("change", ex.Message);
}
```

- [ ] **Step 9.6: Add `ExtraSensorsInResponse_AreIgnored` test**

Covers spec Section 8.1's "Entity filtering: response contains sensors the service didn't ask for; extras are ignored without error." Builds a response object in-line (rather than adding a fifth fixture file) containing the three expected sensors plus a spurious fourth one.

```csharp
[Fact]
public async Task GetTodaysHourlyStatisticsAsync_ExtraSensorsInResponse_AreIgnored()
{
    const string responseWithExtra = """
    {
      "id": 1,
      "type": "result",
      "success": true,
      "result": {
        "sensor.solar_production_energy": [
          {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 3.9}
        ],
        "sensor.grid_import_energy": [
          {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 0.15}
        ],
        "sensor.grid_export_energy": [
          {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 2.95}
        ],
        "sensor.some_other_sensor": [
          {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 99.9}
        ]
      }
    }
    """;
    var script = new List<ScriptEntry>
    {
        new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
        new ScriptEntry.ExpectSend(_ => { }),
        new ScriptEntry.InjectReceive(responseWithExtra),
    };
    var client = new HaStatisticsClient(
        () => new FakeHaWebSocketTransport(script),
        TestOptions(),
        NullLogger<HaStatisticsClient>.Instance);

    var result = await client.GetTodaysHourlyStatisticsAsync();

    Assert.Single(result.SolarProduction);
    Assert.Equal(3.9, result.SolarProduction[0].Kwh);
    Assert.Single(result.GridImport);
    Assert.Single(result.GridExport);
    // The unrelated sensor's 99.9 value never shows up in the result —
    // if it did, daily total aggregation downstream would be wrong.
    Assert.DoesNotContain(result.SolarProduction, b => b.Kwh == 99.9);
    Assert.DoesNotContain(result.GridImport, b => b.Kwh == 99.9);
    Assert.DoesNotContain(result.GridExport, b => b.Kwh == 99.9);
}
```

- [ ] **Step 9.7: Run all HaStatisticsClient tests**

```bash
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~HaStatisticsClientTests"
```

Expected: 7 passed (1 from Task 8 + 6 new).

- [ ] **Step 9.8: Commit**

```bash
git add tests/SolarAnnounce.Tests/Services/HaStatisticsClientTests.cs
git commit -m "test: add HaStatisticsClient edge-case coverage

Partial-day, empty-result, auth-invalid, result-failure,
missing-change-field, and entity-filtering paths. Happy +
error + filtering paths all covered."
```

- [ ] **Step 9.9: Code review**

Dispatch `superpowers:code-reviewer` with spec Section 8.1 as context. Confirm coverage matches the spec bullet list. Any missing test coverage should be called out.

---

## Chunk 3: Chart Renderer, Model Updates, Endpoint Wiring

### Task 10: Implement `ChartRenderer`

**Files:**
- Create: `src/SolarAnnounce/Services/IChartRenderer.cs`
- Create: `src/SolarAnnounce/Services/ChartRenderer.cs`
- Create: `tests/SolarAnnounce.Tests/Services/ChartRendererTests.cs`

ScottPlot 5.x API reference: `new ScottPlot.Plot()`, `plot.Add.Bar(...)`, `plot.Axes.SetLimitsY(min, max)`, `plot.Title(string)`, `plot.SavePng(path, width, height)` or `plot.GetImage(width, height).GetImageBytes(...)`. Verify the exact API before writing — if ScottPlot 5 has changed since this plan was drafted, adapt to the current public API while preserving behavior.

- [ ] **Step 10.1: Create `IChartRenderer.cs`**

```csharp
using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public interface IChartRenderer
{
    byte[] RenderDailyChart(HaStatisticsResult stats, ChartOptions options);
}
```

- [ ] **Step 10.2: Write the first `ChartRendererTests.cs` test**

```csharp
using SolarAnnounce.Models;
using SolarAnnounce.Options;
using SolarAnnounce.Services;
using Xunit;

namespace SolarAnnounce.Tests.Services;

public class ChartRendererTests
{
    private static ChartOptions DefaultOptions() =>
        new(YAxisMinKwh: -8, YAxisMaxKwh: 8, WidthPixels: 1200, HeightPixels: 500);

    private static HaStatisticsResult SampleStats()
    {
        var start = new DateTimeOffset(2026, 4, 10, 0, 0, 0, TimeSpan.FromHours(-7));
        var solar = new List<HourlyBucket>();
        var import = new List<HourlyBucket>();
        var export = new List<HourlyBucket>();
        for (int h = 0; h < 24; h++)
        {
            solar.Add(new HourlyBucket(start.AddHours(h), h is >= 7 and <= 18 ? 2.0 : 0.0));
            import.Add(new HourlyBucket(start.AddHours(h), 0.5));
            export.Add(new HourlyBucket(start.AddHours(h), h is >= 8 and <= 16 ? 1.0 : 0.0));
        }
        return new HaStatisticsResult(
            LocalDate: new DateOnly(2026, 4, 10),
            SolarProduction: solar,
            GridImport: import,
            GridExport: export);
    }

    [Fact]
    public void RenderDailyChart_ProducesNonEmptyPng()
    {
        var renderer = new ChartRenderer();
        var stats = SampleStats();
        var options = DefaultOptions();

        var png = renderer.RenderDailyChart(stats, options);

        Assert.NotNull(png);
        Assert.True(png.Length > 1024, $"Expected a real PNG (>1KB), got {png.Length} bytes");
        // PNG magic: 89 50 4E 47 0D 0A 1A 0A
        Assert.Equal(0x89, png[0]);
        Assert.Equal(0x50, png[1]);
        Assert.Equal(0x4E, png[2]);
        Assert.Equal(0x47, png[3]);
    }
}
```

- [ ] **Step 10.3: Run — verify fails on missing type**

```bash
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~ChartRendererTests"
```

Expected: compile error — `ChartRenderer` not defined.

- [ ] **Step 10.4: Create `ChartRenderer.cs`**

```csharp
using Microsoft.Extensions.Logging;
using ScottPlot;
using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public sealed class ChartRenderer : IChartRenderer
{
    // Muted, email-friendly colors matching HA Energy dashboard palette
    private static readonly Color SolarColor = Color.FromHex("#E38B27");    // orange
    private static readonly Color ImportColor = Color.FromHex("#3A7EB5");   // blue
    private static readonly Color ExportColor = Color.FromHex("#8E6FB8");   // purple

    private readonly ILogger<ChartRenderer>? _logger;

    public ChartRenderer(ILogger<ChartRenderer>? logger = null)
    {
        _logger = logger;
    }

    public byte[] RenderDailyChart(HaStatisticsResult stats, ChartOptions options)
    {
        var plot = new Plot();

        // Build hour-indexed arrays (0-23). Missing hours = 0.
        var solarByHour = ToHourArray(stats.SolarProduction);
        var importByHour = ToHourArray(stats.GridImport);
        var exportByHour = ToHourArray(stats.GridExport);

        WarnOnClip(stats.SolarProduction, options);
        WarnOnClip(stats.GridImport, options);
        WarnOnClipNegative(stats.GridExport, options);

        // Positive stack: solar base, import stacked on top.
        var solarBars = new List<Bar>();
        var importBars = new List<Bar>();
        var exportBars = new List<Bar>();
        for (int h = 0; h < 24; h++)
        {
            solarBars.Add(new Bar { Position = h, Value = solarByHour[h], FillColor = SolarColor });
            importBars.Add(new Bar
            {
                Position = h,
                ValueBase = solarByHour[h],
                Value = solarByHour[h] + importByHour[h],
                FillColor = ImportColor,
            });
            // Export is negative
            exportBars.Add(new Bar { Position = h, Value = -exportByHour[h], FillColor = ExportColor });
        }

        var solarPlot = plot.Add.Bars(solarBars);
        solarPlot.LegendText = "Solar production";
        var importPlot = plot.Add.Bars(importBars);
        importPlot.LegendText = "Grid import";
        var exportPlot = plot.Add.Bars(exportBars);
        exportPlot.LegendText = "Grid export";

        // Fixed Y bounds — no auto-scaling
        plot.Axes.SetLimitsY(options.YAxisMinKwh, options.YAxisMaxKwh);
        plot.Axes.SetLimitsX(-0.5, 23.5);

        plot.Title($"Solar Production for {stats.LocalDate:dddd MMMM dd}");
        plot.YLabel("kWh");
        plot.XLabel("Hour of day");

        plot.ShowLegend(Alignment.LowerCenter);

        // Light-mode styling
        plot.FigureBackground.Color = Color.FromHex("#FFFFFF");
        plot.DataBackground.Color = Color.FromHex("#FAFAFA");

        var image = plot.GetImage(options.WidthPixels, options.HeightPixels);
        return image.GetImageBytes(ImageFormat.Png);
    }

    private static double[] ToHourArray(IReadOnlyList<HourlyBucket> buckets)
    {
        var arr = new double[24];
        foreach (var b in buckets)
        {
            var h = b.HourStart.Hour;
            if (h is >= 0 and < 24)
                arr[h] = b.Kwh;
        }
        return arr;
    }

    private void WarnOnClip(IReadOnlyList<HourlyBucket> buckets, ChartOptions options)
    {
        foreach (var b in buckets)
        {
            if (b.Kwh > options.YAxisMaxKwh)
            {
                _logger?.LogWarning(
                    "Bucket at {HourStart} exceeds YAxisMaxKwh ({Max}): value={Value}. " +
                    "Bar will be clipped; consider raising CHART_Y_AXIS_MAX_KWH.",
                    b.HourStart, options.YAxisMaxKwh, b.Kwh);
            }
        }
    }

    private void WarnOnClipNegative(IReadOnlyList<HourlyBucket> buckets, ChartOptions options)
    {
        // Export buckets are plotted as -Kwh. A bucket "clips" when its plotted
        // value falls below YAxisMinKwh (a negative number).
        var minAbs = Math.Abs(options.YAxisMinKwh);
        foreach (var b in buckets)
        {
            if (b.Kwh > minAbs)
            {
                _logger?.LogWarning(
                    "Export bucket at {HourStart} exceeds |YAxisMinKwh| ({MinAbs}): value={Value}. " +
                    "Bar will be clipped; consider lowering CHART_Y_AXIS_MIN_KWH.",
                    b.HourStart, minAbs, b.Kwh);
            }
        }
    }
}
```

- [ ] **Step 10.5: Run and iterate until passing**

```bash
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~ChartRendererTests.RenderDailyChart_ProducesNonEmptyPng"
```

Expected: PASS. If the ScottPlot 5 API used above differs from what's installed, adapt — the target behavior is: create a plot, add three bar series, set fixed Y limits, add title/labels/legend, export PNG bytes.

- [ ] **Step 10.6: Add `ZeroData_ProducesValidPng` test**

```csharp
[Fact]
public void RenderDailyChart_ZeroData_ProducesValidPng()
{
    var renderer = new ChartRenderer();
    var stats = new HaStatisticsResult(
        LocalDate: new DateOnly(2026, 4, 10),
        SolarProduction: Array.Empty<HourlyBucket>(),
        GridImport: Array.Empty<HourlyBucket>(),
        GridExport: Array.Empty<HourlyBucket>());

    var png = renderer.RenderDailyChart(stats, DefaultOptions());

    Assert.NotNull(png);
    Assert.True(png.Length > 1024);
}
```

- [ ] **Step 10.7: Add `ClipWarning_Logged` test**

```csharp
[Fact]
public void RenderDailyChart_OverBoundsBucket_LogsWarning()
{
    var captured = new List<string>();
    var fakeLogger = new TestLogger<ChartRenderer>(captured);
    var renderer = new ChartRenderer(fakeLogger);

    var start = new DateTimeOffset(2026, 4, 10, 11, 0, 0, TimeSpan.FromHours(-7));
    var stats = new HaStatisticsResult(
        LocalDate: new DateOnly(2026, 4, 10),
        SolarProduction: new[] { new HourlyBucket(start, 12.0) }, // exceeds 8
        GridImport: Array.Empty<HourlyBucket>(),
        GridExport: Array.Empty<HourlyBucket>());

    _ = renderer.RenderDailyChart(stats, DefaultOptions());

    Assert.Contains(captured, m => m.Contains("exceeds YAxisMaxKwh"));
}

// Minimal ILogger<T> capture — inline helper to avoid pulling in a mock lib for one assertion.
private sealed class TestLogger<T> : ILogger<T>
{
    private readonly List<string> _messages;
    public TestLogger(List<string> messages) => _messages = messages;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => _messages.Add(formatter(state, exception));
}
```

Add `using Microsoft.Extensions.Logging;` at the top of the test file if not already present.

- [ ] **Step 10.8: Run all ChartRenderer tests**

```bash
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~ChartRendererTests"
```

Expected: 3 passed.

- [ ] **Step 10.9: Commit**

```bash
git add src/SolarAnnounce/Services/IChartRenderer.cs \
        src/SolarAnnounce/Services/ChartRenderer.cs \
        tests/SolarAnnounce.Tests/Services/ChartRendererTests.cs
git commit -m "feat: add ScottPlot ChartRenderer with fixed Y axis

Renders a 24-hour light-mode bar chart: stacked positive solar+
import, negative export. Fixed Y bounds from ChartOptions; bars
exceeding bounds are clipped and a WARN is logged. Tests cover
happy path, zero data, and clip-warning behavior."
```

- [ ] **Step 10.10: Code review**

Dispatch `superpowers:code-reviewer` with spec Sections 4.2 and 8.1 as context. Confirm the renderer is pure (no I/O, no clock, no env vars), the clip-and-warn behavior is present, and the spec's color palette / legend / title requirements are met.

---

### Task 11: Update `SolarReport`, `EmailReporter`, and their tests

**Files:**
- Modify: `src/SolarAnnounce/Models/SolarReport.cs`
- Modify: `src/SolarAnnounce/Services/EmailReporter.cs`
- Modify: `tests/SolarAnnounce.Tests/Models/SolarReportTests.cs`
- Modify: `tests/SolarAnnounce.Tests/Services/EmailReporterTests.cs`

TDD order: update tests first so they fail against the old code, then update the production code to make them pass.

- [ ] **Step 11.1: Rewrite `SolarReportTests.cs` for the new shape**

Full replacement of the test file — all four old tests are replaced:

```csharp
using Xunit;
using SolarAnnounce.Models;

namespace SolarAnnounce.Tests.Models;

public class SolarReportTests
{
    [Fact]
    public void SolarReport_WithChart_HoldsChartPng()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("12.5kWh", new DateOnly(2026, 2, 17), png);

        Assert.Equal("12.5kWh", report.DailyEnergy);
        Assert.Equal(new DateOnly(2026, 2, 17), report.ReportDate);
        Assert.Same(png, report.ChartPng);
    }

    [Fact]
    public void SolarReport_NullChart_HoldsNull()
    {
        var report = new SolarReport("0.00kWh", new DateOnly(2026, 2, 17), null);

        Assert.Equal("0.00kWh", report.DailyEnergy);
        Assert.Null(report.ChartPng);
    }
}
```

- [ ] **Step 11.2: Rewrite `EmailReporterTests.cs` for the new shape**

Full replacement (only three tests — the HasProduction gating is gone):

```csharp
using Xunit;
using MimeKit;
using SolarAnnounce.Models;
using SolarAnnounce.Options;
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class EmailReporterTests
{
    private static readonly SmtpOptions TestSmtp = new(
        Host: "smtp.test",
        Port: 587,
        User: "u",
        Password: "p",
        FromAddress: "solar@example.com",
        Recipients: new[] { "user1@example.com", "user2@example.com" });

    [Fact]
    public void BuildMessage_WithChart_AttachesPng()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("12.5kWh", new DateOnly(2026, 2, 17), png);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Equal("solar@example.com", message.From.Mailboxes.First().Address);
        Assert.Equal(2, message.To.Mailboxes.Count());
        Assert.Contains("12.5kWh", message.TextBody);
        Assert.Contains("February", message.Subject);
        Assert.True(message.Attachments.Any(), "Expected chart attachment");
    }

    [Fact]
    public void BuildMessage_ZeroProductionWithChart_StillAttaches()
    {
        // New behavior: no HasProduction gating. Chart attaches whenever ChartPng is non-null,
        // even on a zero-production day. Empty-bar charts still carry grid-import info.
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("0.00kWh", new DateOnly(2026, 2, 17), png);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Contains("0.00kWh", message.TextBody);
        Assert.True(message.Attachments.Any(), "Chart should attach on zero-production days too");
    }

    [Fact]
    public void BuildMessage_NullChart_NoAttachment()
    {
        var report = new SolarReport("0.00kWh", new DateOnly(2026, 2, 17), null);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.False(message.Attachments.Any(), "No attachment when ChartPng is null");
    }

    [Fact]
    public void BuildMessage_SubjectContainsDateAndDay()
    {
        var report = new SolarReport("8.00kWh", new DateOnly(2026, 2, 17), new byte[] { 1 });

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Contains("Tuesday", message.Subject);
        Assert.Contains("February 17", message.Subject);
    }
}
```

- [ ] **Step 11.3: Run tests — verify they fail**

```bash
dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~SolarReportTests|FullyQualifiedName~EmailReporterTests"
```

Expected: compile errors because `SolarReport.ChartPng` doesn't exist yet and `EmailReporter.BuildMessage` signature is different.

- [ ] **Step 11.4: Update `SolarReport.cs`**

```csharp
namespace SolarAnnounce.Models;

public record SolarReport(string DailyEnergy, DateOnly ReportDate, byte[]? ChartPng);
```

(`HasProduction` is removed entirely.)

- [ ] **Step 11.5: Update `EmailReporter.cs`**

```csharp
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Serilog;
using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public class EmailReporter : IEmailReporter
{
    private readonly SmtpOptions _options;

    public EmailReporter(SmtpOptions options)
    {
        _options = options;
    }

    public static MimeMessage BuildMessage(SolarReport report, SmtpOptions options)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(options.FromAddress));
        foreach (var recipient in options.Recipients)
            message.To.Add(MailboxAddress.Parse(recipient));

        message.Subject = $"Solar Production for {report.ReportDate:dddd MMMM dd}";

        var builder = new BodyBuilder
        {
            TextBody = $"Solar Production: {report.DailyEnergy}",
        };

        if (report.ChartPng is not null)
        {
            builder.Attachments.Add("solarchart.png", report.ChartPng,
                new ContentType("image", "png"));
        }

        message.Body = builder.ToMessageBody();
        return message;
    }

    public async Task SendDailyReportAsync(SolarReport report, CancellationToken cancellationToken = default)
    {
        var message = BuildMessage(report, _options);

        using var client = new SmtpClient();
        await client.ConnectAsync(_options.Host, _options.Port, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(_options.User, _options.Password, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);

        Log.Information("Email sent to {Recipients}: {Subject}", _options.Recipients, message.Subject);
    }
}
```

- [ ] **Step 11.6: Update `TigoScraper.cs` for the new `SolarReport` shape**

`TigoScraper.cs` constructs `SolarReport` in two places with the old `DateTime` + `ChartScreenshot` fields. Both need to use `DateOnly` + `ChartPng` (the field was renamed, but since `SolarReport` is positional, only the type at position 2 and the argument name changed). In `src/SolarAnnounce/Services/TigoScraper.cs`:

```csharp
// Replace existing (around line 57):
//   return new SolarReport("0kWh", DateTime.Now.Date, null);
// with:
    return new SolarReport("0kWh", DateOnly.FromDateTime(DateTime.Now), null);

// Replace existing (around line 81):
//   return new SolarReport(energyText, DateTime.Now.Date, chartScreenshot);
// with:
    return new SolarReport(energyText, DateOnly.FromDateTime(DateTime.Now), chartScreenshot);
```

No other TigoScraper changes — it keeps using Playwright, its selectors, and its screenshot bytes (which now arrive via the renamed `ChartPng` argument).

- [ ] **Step 11.7: Update the SMTP DI registration in `Program.cs`**

The existing `Program.cs` constructs `EmailReporter` with six positional arguments. It now takes a single `SmtpOptions`. Replace *only* the SMTP-related lines in `Program.cs`; leave the `ITigoScraper` registration and endpoint handler untouched — Task 12 rewrites the whole file. This is a minimal targeted edit to keep the commit green.

In `src/SolarAnnounce/Program.cs`, replace:

```csharp
    var smtpHost = builder.Configuration["SMTP_HOST"]
        ?? throw new InvalidOperationException("SMTP_HOST is required");
    var smtpPort = int.Parse(builder.Configuration["SMTP_PORT"] ?? "587");
    var smtpUser = builder.Configuration["SMTP_USER"]
        ?? throw new InvalidOperationException("SMTP_USER is required");
    var smtpPassword = builder.Configuration["SMTP_PASSWORD"]
        ?? throw new InvalidOperationException("SMTP_PASSWORD is required");
    var emailFrom = builder.Configuration["EMAIL_FROM"]
        ?? throw new InvalidOperationException("EMAIL_FROM is required");
    var emailRecipients = (builder.Configuration["EMAIL_RECIPIENTS"]
        ?? throw new InvalidOperationException("EMAIL_RECIPIENTS is required"))
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
```

with:

```csharp
    var smtpOptions = new SolarAnnounce.Options.SmtpOptions(
        Host: builder.Configuration["SMTP_HOST"]
            ?? throw new InvalidOperationException("SMTP_HOST is required"),
        Port: int.Parse(builder.Configuration["SMTP_PORT"] ?? "587"),
        User: builder.Configuration["SMTP_USER"]
            ?? throw new InvalidOperationException("SMTP_USER is required"),
        Password: builder.Configuration["SMTP_PASSWORD"]
            ?? throw new InvalidOperationException("SMTP_PASSWORD is required"),
        FromAddress: builder.Configuration["EMAIL_FROM"]
            ?? throw new InvalidOperationException("EMAIL_FROM is required"),
        Recipients: (builder.Configuration["EMAIL_RECIPIENTS"]
            ?? throw new InvalidOperationException("EMAIL_RECIPIENTS is required"))
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
```

And replace:

```csharp
    builder.Services.AddTransient<IEmailReporter>(_ =>
        new EmailReporter(smtpHost, smtpPort, smtpUser, smtpPassword, emailFrom, emailRecipients));
```

with:

```csharp
    builder.Services.AddTransient<IEmailReporter>(_ => new EmailReporter(smtpOptions));
```

- [ ] **Step 11.8: Build and run full test suite**

```bash
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
dotnet test tests/SolarAnnounce.Tests/
```

Expected: both build and all tests pass. Every commit in this plan is intended to leave the tree green. If something else breaks (e.g., an unrelated compile error), fix it before committing.

- [ ] **Step 11.9: Commit**

```bash
git add src/SolarAnnounce/Models/SolarReport.cs \
        src/SolarAnnounce/Services/EmailReporter.cs \
        src/SolarAnnounce/Services/TigoScraper.cs \
        src/SolarAnnounce/Program.cs \
        tests/SolarAnnounce.Tests/Models/SolarReportTests.cs \
        tests/SolarAnnounce.Tests/Services/EmailReporterTests.cs
git commit -m "refactor: update SolarReport shape; chart always attaches

- ChartScreenshot -> ChartPng
- DateTime -> DateOnly (time-of-day no longer meaningful)
- HasProduction removed; chart attaches whenever ChartPng is non-null
- EmailReporter takes SmtpOptions instead of 6 positional params
- TigoScraper updated to produce the new SolarReport shape
- Program.cs SMTP DI registration switched to SmtpOptions

Everything still compiles and all tests still pass. The full
HA endpoint wiring (DATA_SOURCE flag, HaStatisticsClient DI)
lands in the next commit."
```

- [ ] **Step 11.10: Code review**

Dispatch `superpowers:code-reviewer` with spec Section 4.3 as context. Confirm `HasProduction` removal is consistent across tests and code, the chart attaches unconditionally when `ChartPng != null`, and the new `BuildMessage(report, options)` signature matches the spec.

---

### Task 12: Wire `Program.cs` with the `DATA_SOURCE` feature flag

**Files:**
- Modify: `src/SolarAnnounce/Program.cs`

The endpoint supports both the old Tigo path and the new HA path, selectable via `DATA_SOURCE=tigo|ha` (default `tigo`). This is the temporary feature flag that gets removed in Task 14 (Phase 5).

- [ ] **Step 12.1: Replace `Program.cs` with the dual-path version**

```csharp
using Serilog;
using SolarAnnounce.Models;
using SolarAnnounce.Options;
using SolarAnnounce.Services;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog();

    // --- Config: SMTP (shared by both data sources) ---
    var smtpOptions = new SmtpOptions(
        Host: Required(builder.Configuration, "SMTP_HOST"),
        Port: int.Parse(builder.Configuration["SMTP_PORT"] ?? "587"),
        User: Required(builder.Configuration, "SMTP_USER"),
        Password: Required(builder.Configuration, "SMTP_PASSWORD"),
        FromAddress: Required(builder.Configuration, "EMAIL_FROM"),
        Recipients: Required(builder.Configuration, "EMAIL_RECIPIENTS")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    builder.Services.AddSingleton(smtpOptions);
    builder.Services.AddTransient<IEmailReporter>(sp =>
        new EmailReporter(sp.GetRequiredService<SmtpOptions>()));

    // --- Config: data source selection ---
    var dataSource = (builder.Configuration["DATA_SOURCE"] ?? "tigo").ToLowerInvariant();

    if (dataSource == "tigo")
    {
        var tigoUrl = Required(builder.Configuration, "TIGO_PORTAL_URL");
        builder.Services.AddTransient<ITigoScraper>(_ => new TigoScraper(tigoUrl));
    }
    else if (dataSource == "ha")
    {
        var tz = Required(builder.Configuration, "TZ");
        var haOptions = new HaClientOptions(
            Url: Required(builder.Configuration, "HA_URL"),
            Token: Required(builder.Configuration, "HA_TOKEN"),
            SolarSensor: Required(builder.Configuration, "HA_SENSOR_SOLAR"),
            GridImportSensor: Required(builder.Configuration, "HA_SENSOR_GRID_IMPORT"),
            GridExportSensor: Required(builder.Configuration, "HA_SENSOR_GRID_EXPORT"),
            Timezone: tz);
        var chartOptions = new ChartOptions(
            YAxisMinKwh: double.Parse(builder.Configuration["CHART_Y_AXIS_MIN_KWH"] ?? "-8"),
            YAxisMaxKwh: double.Parse(builder.Configuration["CHART_Y_AXIS_MAX_KWH"] ?? "8"),
            WidthPixels: int.Parse(builder.Configuration["CHART_WIDTH_PIXELS"] ?? "1200"),
            HeightPixels: int.Parse(builder.Configuration["CHART_HEIGHT_PIXELS"] ?? "500"));

        builder.Services.AddSingleton(haOptions);
        builder.Services.AddSingleton(chartOptions);
        builder.Services.AddTransient<IHaStatisticsClient>(sp =>
            new HaStatisticsClient(
                sp.GetRequiredService<HaClientOptions>(),
                sp.GetRequiredService<ILogger<HaStatisticsClient>>()));
        builder.Services.AddTransient<IChartRenderer>(sp =>
            new ChartRenderer(sp.GetRequiredService<ILogger<ChartRenderer>>()));
    }
    else
    {
        throw new InvalidOperationException(
            $"Unknown DATA_SOURCE '{dataSource}'. Valid values: 'tigo', 'ha'.");
    }

    var app = builder.Build();

    app.MapGet("/solarproduction", async (
        IServiceProvider sp,
        IEmailReporter emailReporter,
        bool email = false,
        CancellationToken cancellationToken = default) =>
    {
        Log.Information("Solar production requested (email={Email}, source={Source})", email, dataSource);

        SolarReport report;
        try
        {
            report = dataSource switch
            {
                "tigo" => await FetchTigoReportAsync(sp, cancellationToken),
                "ha" => await FetchHaReportAsync(sp, cancellationToken),
                _ => throw new InvalidOperationException("unreachable"),
            };
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Data fetch failed (source={Source})", dataSource);
            return Results.Text("unobtainable.");
        }

        Log.Information("Production: {Energy}", report.DailyEnergy);

        if (email)
        {
            try { await emailReporter.SendDailyReportAsync(report, cancellationToken); }
            catch (Exception ex) { Log.Error(ex, "Email report failed"); }
        }

        return Results.Text(report.DailyEnergy);
    });

    Log.Information("SolarAnnounce starting on port 8117 (DATA_SOURCE={Source})", dataSource);
    app.Run();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "SolarAnnounce terminated unexpectedly");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

static string Required(IConfiguration config, string key) =>
    config[key] ?? throw new InvalidOperationException($"{key} is required");

static async Task<SolarReport> FetchTigoReportAsync(IServiceProvider sp, CancellationToken ct)
{
    var scraper = sp.GetRequiredService<ITigoScraper>();
    return await scraper.GetDailyReportAsync(ct);
}

static async Task<SolarReport> FetchHaReportAsync(IServiceProvider sp, CancellationToken ct)
{
    var client = sp.GetRequiredService<IHaStatisticsClient>();
    var renderer = sp.GetRequiredService<IChartRenderer>();
    var chartOptions = sp.GetRequiredService<ChartOptions>();

    var stats = await client.GetTodaysHourlyStatisticsAsync(ct);
    var dailyKwh = stats.SolarProduction.Sum(b => b.Kwh);
    var dailyEnergy = $"{dailyKwh:F2}kWh";
    var chartPng = renderer.RenderDailyChart(stats, chartOptions);
    return new SolarReport(dailyEnergy, stats.LocalDate, chartPng);
}
```

`TigoScraper.cs` was already updated in Task 11 Step 11.6 to produce the new `SolarReport` shape, so no additional edits to TigoScraper are needed here. The Task 11 SMTP DI lines are now superseded by the rewrite above.

- [ ] **Step 12.2: Build**

```bash
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: build succeeds. If there are any other call sites referencing the old `SolarReport` fields, fix them.

- [ ] **Step 12.3: Run full test suite**

```bash
dotnet test tests/SolarAnnounce.Tests/
```

Expected: all tests pass.

- [ ] **Step 12.4: Smoke-test both paths with dotnet run**

`dotnet run` does **not** auto-load `.env` — `docker-compose`'s `env_file` does that at runtime, but a plain `dotnet run` shell does not. Source `.env` manually into the shell environment first:

```bash
cd /Users/kmills/repos/containers/solar-announce-ha
# Load .env into the shell environment for both runs.
set -a; source .env; set +a
# .env should already have: TIGO_PORTAL_URL, SMTP_*, EMAIL_* (baseline)
# .env should also have:    HA_URL, HA_TOKEN, HA_SENSOR_*, TZ, CHART_* (for the ha path)

# First run: Tigo path
DATA_SOURCE=tigo dotnet run --project src/SolarAnnounce/SolarAnnounce.csproj &
SERVER_PID=$!
sleep 5
curl -v http://localhost:8117/solarproduction
kill $SERVER_PID
wait $SERVER_PID 2>/dev/null
```

Expected: plain-text kWh response (e.g. `12.71kWh`) OR `unobtainable.` if Tigo is currently unreachable. Either is acceptable — this is a smoke test of the endpoint path, not of Tigo correctness.

Then repeat with `DATA_SOURCE=ha`:

```bash
DATA_SOURCE=ha dotnet run --project src/SolarAnnounce/SolarAnnounce.csproj &
SERVER_PID=$!
sleep 5
curl -v http://localhost:8117/solarproduction
kill $SERVER_PID
wait $SERVER_PID 2>/dev/null
```

Expected: plain-text kWh response from HA's data. If `unobtainable.`, check the container logs for the specific failure (most likely HA_TOKEN not set, wrong sensor name, or HA unreachable).

- [ ] **Step 12.5: Commit**

Task 11 already committed the `TigoScraper.cs` update and the SMTP DI switch; this commit should contain only the new `Program.cs` wiring:

```bash
git add src/SolarAnnounce/Program.cs
git commit -m "feat: wire DATA_SOURCE flag for HA/Tigo dual-path

Program.cs now routes /solarproduction to either the existing
TigoScraper or the new HaStatisticsClient + ChartRenderer pipeline
based on DATA_SOURCE. Default is 'tigo' so existing deployments
are unaffected until the .env flips to 'ha'. The flag and the
tigo branch both go away in Phase 5."
```

- [ ] **Step 12.6: Code review**

Dispatch `superpowers:code-reviewer` with spec Sections 4.4 and 9.2 as context. Confirm:
- The feature flag defaults to `tigo`
- Both paths produce a valid `SolarReport`
- The HA path sources `ReportDate` from `stats.LocalDate` (per spec 4.4 step 4)
- Failure in either path collapses to `"unobtainable."`
- Email failure still returns the daily kWh string
- Task 11's `TigoScraper.cs` + SMTP DI commits are present in the history so each commit was green independently

---

## Chunk 4: Deployment, Docs, Side-by-Side Verification, and Cleanup

### Task 13: Docker, docker-compose, and `.env.example` updates

**Files:**
- Modify: `Dockerfile`
- Modify: `docker-compose.yml`
- Modify: `.env.example`

Goal: make the container build and run under `DATA_SOURCE=ha` with the new env vars. The Playwright install steps stay in the Dockerfile for now (both paths need to work during Phase 3 verification). Full Playwright removal happens in Task 17.

- [ ] **Step 13.1: Update `.env.example`**

Replace the whole file content:

```ini
# --- Data source selection (temporary during migration) ---
# tigo = scrape the Tigo portal (legacy)
# ha   = query Home Assistant statistics (new)
DATA_SOURCE=ha

# --- Home Assistant (used when DATA_SOURCE=ha) ---
HA_URL=http://YOUR_HOME_ASSISTANT_HOST:8123
HA_TOKEN=YOUR_LONG_LIVED_ACCESS_TOKEN
HA_SENSOR_SOLAR=sensor.your_solar_production_energy
HA_SENSOR_GRID_IMPORT=sensor.your_grid_import_energy
HA_SENSOR_GRID_EXPORT=sensor.your_grid_export_energy

# --- Timezone ---
# Single source of truth: TZ is both the process-level timezone and the
# value the HA client uses for its "today" boundary calculation.
TZ=Your/Timezone

# --- Chart bounds (kWh per hour) ---
CHART_Y_AXIS_MAX_KWH=8
CHART_Y_AXIS_MIN_KWH=-8
CHART_WIDTH_PIXELS=1200
CHART_HEIGHT_PIXELS=500

# --- Tigo portal (used only when DATA_SOURCE=tigo — legacy) ---
# Deletable after HA path is verified in Phase 5.
TIGO_PORTAL_URL=https://smart.tigoenergy.com/p/YOUR_SYSTEM/fleet/system/charts/index

# --- Email (SMTP) ---
SMTP_HOST=your-smtp-host
SMTP_PORT=587
SMTP_USER=your-smtp-user
SMTP_PASSWORD=your-app-specific-password
EMAIL_FROM=your-sender@example.com
EMAIL_RECIPIENTS=user1@example.com,user2@example.com
```

- [ ] **Step 13.2: Verify `docker-compose.yml`**

Read current file; it should already be:

```yaml
services:
  solar-announce:
    build: .
    env_file: .env
    restart: unless-stopped
    container_name: solar-announce
    ports:
      - "8117:8117"
```

No change needed — `env_file: .env` already picks up all the new variables including `TZ`. If the file has drifted, restore to this shape.

- [ ] **Step 13.3: Verify the existing Dockerfile still builds**

```bash
docker build -t solar-announce:feature-ha .
```

Expected: build succeeds with Playwright still installed. (We intentionally don't remove Playwright yet.)

- [ ] **Step 13.4: Smoke-test the container end-to-end**

```bash
docker run --rm --env-file .env -e DATA_SOURCE=ha -p 8117:8117 --name solar-test solar-announce:feature-ha &
sleep 8
curl -v http://localhost:8117/solarproduction?email=true
docker stop solar-test
```

Expected: kWh string returned, email delivered with new chart attached. Check your inbox for the chart PNG and confirm:
- Fixed ±8 kWh Y axis
- Light mode (white background)
- Three color series (orange solar, blue import, purple export)
- Legend visible
- Title contains the current date

If the chart looks wrong, fix the renderer in Task 10, re-run tests, rebuild, re-test.

- [ ] **Step 13.5: Commit**

```bash
git add .env.example
git commit -m "docs: update .env.example for DATA_SOURCE=ha path

Adds HA_URL/HA_TOKEN/HA_SENSOR_*, TZ, and CHART_* vars.
TIGO_PORTAL_URL kept until Phase 5 (DATA_SOURCE=tigo path
is still supported for side-by-side verification).

All values are generic placeholders; real values live in the
gitignored .env only."
```

- [ ] **Step 13.6: Code review**

Dispatch `superpowers:code-reviewer`. Confirm `.env.example` uses only placeholders (no real hostnames/tokens/sensor IDs), `TZ` is positioned as the single source of truth, and the file structure reads cleanly.

---

### Task 14: Documentation — README and CLAUDE.md

**Files:**
- Modify: `README.md`
- Modify: `CLAUDE.md`

- [ ] **Step 14.1: Rewrite `README.md`**

```markdown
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

**Response:** Plain text. On success: `12.71kWh`. On upstream failure: `unobtainable.`

```bash
# Text only (for HA TTS)
curl http://localhost:8117/solarproduction

# Text + email
curl "http://localhost:8117/solarproduction?email=true"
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
```

- [ ] **Step 14.2: Rewrite `CLAUDE.md`**

Replace the Project Overview, Architecture, and NuGet Dependencies sections. Keep Build & Run commands but update the description:

```markdown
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

Fetches today's solar production from Home Assistant.

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `email` | bool | `false` | Send email report with chart PNG attachment |

**Response**: Plain text energy string (e.g. `12.71kWh`), or `unobtainable.` on any upstream failure.

```bash
# Text only
curl http://localhost:8117/solarproduction

# Text + email
curl "http://localhost:8117/solarproduction?email=true"
```

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. The `.env` file is gitignored — never commit secrets. Network info (hostnames, tokens, specific sensor entity IDs) is considered sensitive and must never appear in committed files.

## Architecture

### Execution Flow
1. Container starts → ASP.NET Core Web API on port 8117
2. Home Assistant automation sends `GET /solarproduction?email=true` at sunset
3. `HaStatisticsClient` — opens a WebSocket to HA, performs auth handshake, fetches today's hourly `change` values for the three configured sensors
4. `ChartRenderer` — uses ScottPlot to draw a fixed-Y-axis light-mode bar chart PNG
5. If `email=true`: `EmailReporter.SendDailyReportAsync()` — MailKit SMTP with chart attachment
6. Returns daily solar total as plain text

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
```

- [ ] **Step 14.3: Commit**

```bash
git add README.md CLAUDE.md
git commit -m "docs: update README and CLAUDE.md for HA-sourced architecture

README now documents the HA path as the primary data source and
lists all required env vars. CLAUDE.md's architecture section
reflects the new component breakdown and drops the Playwright/
Tigo brittleness caveat."
```

- [ ] **Step 14.4: Code review**

Dispatch `superpowers:code-reviewer`. Confirm the docs accurately describe the new architecture, no real network values leaked in, and the `DATA_SOURCE=tigo` legacy path is acknowledged but not promoted.

---

### Task 15: Phase 3 — Side-by-side verification (manual gate, no code changes)

**Files:** none. This is a checklist the user runs.

- [ ] **Step 15.1: Run the Tigo path as baseline**

```bash
docker run --rm --env-file .env -e DATA_SOURCE=tigo -p 8117:8117 --name solar-tigo solar-announce:feature-ha &
sleep 10
curl "http://localhost:8117/solarproduction?email=true"
docker stop solar-tigo
```

Expected: daily kWh from Tigo, email with the old screenshot-style chart. Record the kWh value: _______

- [ ] **Step 15.2: Run the HA path**

```bash
docker run --rm --env-file .env -e DATA_SOURCE=ha -p 8117:8117 --name solar-ha solar-announce:feature-ha &
sleep 10
curl "http://localhost:8117/solarproduction?email=true"
docker stop solar-ha
```

Expected: daily kWh from HA, email with the new ScottPlot chart. Record the kWh value: _______

- [ ] **Step 15.3: Compare**

The two daily totals should be within ~5% of each other. They won't match exactly — they're computed from different sensors at different points in the chain. If they disagree by more than 5%:

- Check which sensor is measuring at the correct point (after the inverter, not before)
- Check HA's Energy dashboard to see what HA itself reports for today
- The HA Energy dashboard number is the source of truth; the solar-announce HA path should match it to within rounding precision

- [ ] **Step 15.4: Visual QA of the new chart**

Open the HA-path email. Check:
- [ ] Fixed Y axis (±8 kWh) — verify by comparing two different days
- [ ] Light mode (white background)
- [ ] Three color series visible (orange solar, blue import, purple export)
- [ ] Legend present and readable
- [ ] Title contains today's date
- [ ] Bars align with hours 0-23

- [ ] **Step 15.5: Multi-day soak test (user judgment)**

Let the HA path run as a scheduled HA automation for N days (user's call — 1 day to 1 week). Confirm TTS announcements still work. Confirm no `unobtainable.` responses except on actual HA downtime. If any issues, fix and re-verify.

- [ ] **Step 15.6: User sign-off**

The user confirms the HA path is trusted and ready for cutover. No commit — this is a manual gate.

---

### Task 16: Phase 4 — Cut over to HA by default

**Files:**
- Modify: `.env` (runtime, gitignored)
- Modify: `.env.example` (already done in Task 13)

- [ ] **Step 16.1: Set `DATA_SOURCE=ha` in the deployed `.env`**

This is a runtime-only change on the deployment host:

```bash
# On the deployment host, edit .env:
# DATA_SOURCE=ha
```

- [ ] **Step 16.2: Restart the container**

```bash
docker-compose up -d --build
```

- [ ] **Step 16.3: Let it run for a few sunset cycles**

Observe the HA automation logs and the container logs. If all is well, proceed to Phase 5.

---

### Task 17: Phase 5 — Delete Tigo

**Files:**
- Delete: `src/SolarAnnounce/Services/TigoScraper.cs`
- Delete: `src/SolarAnnounce/Services/ITigoScraper.cs`
- Modify: `src/SolarAnnounce/SolarAnnounce.csproj` — remove `Microsoft.Playwright`
- Modify: `src/SolarAnnounce/Program.cs` — remove `DATA_SOURCE` branching
- Modify: `Dockerfile` — switch to plain `aspnet` base image, drop all Playwright steps
- Modify: `.env.example` — remove `TIGO_PORTAL_URL` and the `DATA_SOURCE` block
- Modify: `README.md` — remove `DATA_SOURCE` and `TIGO_PORTAL_URL` rows from the env-var table
- Modify: `CLAUDE.md` — drop any remaining Tigo references if present

- [ ] **Step 17.1: Delete Tigo source files**

```bash
rm src/SolarAnnounce/Services/TigoScraper.cs \
   src/SolarAnnounce/Services/ITigoScraper.cs
```

- [ ] **Step 17.2: Remove Playwright from `.csproj`**

Edit `src/SolarAnnounce/SolarAnnounce.csproj` and delete the line:

```xml
    <PackageReference Include="Microsoft.Playwright" Version="1.*" />
```

- [ ] **Step 17.3: Simplify `Program.cs` to HA-only**

Delete the `DATA_SOURCE` branching and the Tigo DI registration. The endpoint handler becomes a straight-line HA pipeline. Full replacement:

```csharp
using Serilog;
using SolarAnnounce.Models;
using SolarAnnounce.Options;
using SolarAnnounce.Services;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog();

    var smtpOptions = new SmtpOptions(
        Host: Required(builder.Configuration, "SMTP_HOST"),
        Port: int.Parse(builder.Configuration["SMTP_PORT"] ?? "587"),
        User: Required(builder.Configuration, "SMTP_USER"),
        Password: Required(builder.Configuration, "SMTP_PASSWORD"),
        FromAddress: Required(builder.Configuration, "EMAIL_FROM"),
        Recipients: Required(builder.Configuration, "EMAIL_RECIPIENTS")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    var haOptions = new HaClientOptions(
        Url: Required(builder.Configuration, "HA_URL"),
        Token: Required(builder.Configuration, "HA_TOKEN"),
        SolarSensor: Required(builder.Configuration, "HA_SENSOR_SOLAR"),
        GridImportSensor: Required(builder.Configuration, "HA_SENSOR_GRID_IMPORT"),
        GridExportSensor: Required(builder.Configuration, "HA_SENSOR_GRID_EXPORT"),
        Timezone: Required(builder.Configuration, "TZ"));

    var chartOptions = new ChartOptions(
        YAxisMinKwh: double.Parse(builder.Configuration["CHART_Y_AXIS_MIN_KWH"] ?? "-8"),
        YAxisMaxKwh: double.Parse(builder.Configuration["CHART_Y_AXIS_MAX_KWH"] ?? "8"),
        WidthPixels: int.Parse(builder.Configuration["CHART_WIDTH_PIXELS"] ?? "1200"),
        HeightPixels: int.Parse(builder.Configuration["CHART_HEIGHT_PIXELS"] ?? "500"));

    builder.Services.AddSingleton(smtpOptions);
    builder.Services.AddSingleton(haOptions);
    builder.Services.AddSingleton(chartOptions);
    builder.Services.AddTransient<IEmailReporter>(sp =>
        new EmailReporter(sp.GetRequiredService<SmtpOptions>()));
    builder.Services.AddTransient<IHaStatisticsClient>(sp =>
        new HaStatisticsClient(
            sp.GetRequiredService<HaClientOptions>(),
            sp.GetRequiredService<ILogger<HaStatisticsClient>>()));
    builder.Services.AddTransient<IChartRenderer>(sp =>
        new ChartRenderer(sp.GetRequiredService<ILogger<ChartRenderer>>()));

    var app = builder.Build();

    app.MapGet("/solarproduction", async (
        IHaStatisticsClient haClient,
        IChartRenderer chartRenderer,
        IEmailReporter emailReporter,
        ChartOptions opts,
        bool email = false,
        CancellationToken ct = default) =>
    {
        Log.Information("Solar production requested (email={Email})", email);

        HaStatisticsResult stats;
        try { stats = await haClient.GetTodaysHourlyStatisticsAsync(ct); }
        catch (Exception ex)
        {
            Log.Error(ex, "HA statistics fetch failed");
            return Results.Text("unobtainable.");
        }

        var dailyKwh = stats.SolarProduction.Sum(b => b.Kwh);
        var dailyEnergy = $"{dailyKwh:F2}kWh";
        var chartPng = chartRenderer.RenderDailyChart(stats, opts);
        var report = new SolarReport(dailyEnergy, stats.LocalDate, chartPng);

        Log.Information("Production: {Energy}", report.DailyEnergy);

        if (email)
        {
            try { await emailReporter.SendDailyReportAsync(report, ct); }
            catch (Exception ex) { Log.Error(ex, "Email report failed"); }
        }

        return Results.Text(report.DailyEnergy);
    });

    Log.Information("SolarAnnounce starting on port 8117");
    app.Run();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "SolarAnnounce terminated unexpectedly");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

static string Required(IConfiguration config, string key) =>
    config[key] ?? throw new InvalidOperationException($"{key} is required");
```

- [ ] **Step 17.4: Rewrite the Dockerfile without Playwright**

Full replacement:

```dockerfile
# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/SolarAnnounce/SolarAnnounce.csproj ./SolarAnnounce/
RUN dotnet restore SolarAnnounce/SolarAnnounce.csproj
COPY src/SolarAnnounce/ ./SolarAnnounce/
RUN dotnet publish SolarAnnounce/SolarAnnounce.csproj -c Release -o /app

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_URLS=http://+:8117
EXPOSE 8117/tcp
ENTRYPOINT ["dotnet", "SolarAnnounce.dll"]
```

Note: `TZ` is no longer set as an `ENV` line in the Dockerfile — it comes from `.env` via docker-compose's `env_file` directive, which keeps the container timezone in sync with the `HaClientOptions.Timezone` field.

- [ ] **Step 17.5: Update `.env.example` to remove legacy entries**

Delete these two blocks from `.env.example`:

```ini
# --- Data source selection (temporary during migration) ---
# tigo = scrape the Tigo portal (legacy)
# ha   = query Home Assistant statistics (new)
DATA_SOURCE=ha
```

```ini
# --- Tigo portal (used only when DATA_SOURCE=tigo — legacy) ---
# Deletable after HA path is verified in Phase 5.
TIGO_PORTAL_URL=https://smart.tigoenergy.com/p/YOUR_SYSTEM/fleet/system/charts/index
```

- [ ] **Step 17.6: Remove the legacy rows from `README.md`**

Task 14 left `DATA_SOURCE` and `TIGO_PORTAL_URL` rows in the README env-var table along with a "for the legacy Tigo scraper" description for `DATA_SOURCE`. Open `README.md` and delete:

1. The `DATA_SOURCE` row from the env-var table (and any surrounding prose referring to the dual-path flag)
2. The `TIGO_PORTAL_URL` row from the env-var table

Also scan for any remaining narrative text about the "Tigo path" or "legacy scraper" and remove it. The README should read as if HA was always the only data source.

- [ ] **Step 17.7: Build**

```bash
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
```

Expected: build succeeds.

- [ ] **Step 17.8: Run all tests**

```bash
dotnet test tests/SolarAnnounce.Tests/
```

Expected: all tests still pass. The Tigo path had no unit tests, so nothing should be broken by its removal.

- [ ] **Step 17.9: Docker build — verify image shrinks**

```bash
docker build -t solar-announce:ha-only .
docker image ls solar-announce
```

Expected: build succeeds with no Playwright-related RUN steps. Compare the new image size against `solar-announce:feature-ha` (which still has Playwright) — the reduction should be several hundred MB.

- [ ] **Step 17.10: Smoke-test the Tigo-free container**

```bash
docker run --rm --env-file .env -p 8117:8117 --name solar-ha-only solar-announce:ha-only &
sleep 5
curl "http://localhost:8117/solarproduction?email=true"
docker stop solar-ha-only
```

Expected: daily kWh string, email delivered with ScottPlot chart.

- [ ] **Step 17.11: Scoped sanity sweep for residual references**

Run a scoped grep — **not** a repo-wide one, because `docs/superpowers/plans/` deliberately contains "tigo" and "playwright" references as part of the migration narrative and would cause false matches. Scope to source, test, config, and user-facing docs:

```bash
# Source + tests + deployment config + user-facing docs
grep -r -i tigo src/ tests/ Dockerfile docker-compose.yml .env.example README.md CLAUDE.md
grep -r -i playwright src/ tests/ Dockerfile docker-compose.yml .env.example README.md CLAUDE.md
```

Expected: both return nothing.

- [ ] **Step 17.12: Explicitly stage deletions and the modified files**

```bash
# Stage deletions explicitly so the commit doesn't accidentally pick up
# unrelated Services/ edits.
git rm src/SolarAnnounce/Services/TigoScraper.cs \
       src/SolarAnnounce/Services/ITigoScraper.cs

# Stage only the files this task is meant to modify.
git add src/SolarAnnounce/SolarAnnounce.csproj \
        src/SolarAnnounce/Program.cs \
        Dockerfile \
        .env.example \
        README.md
```

- [ ] **Step 17.13: Commit**

```bash
git commit -m "chore: remove Tigo scraper and Playwright dependency

HA path has been verified in side-by-side testing. Drops:

- TigoScraper.cs, ITigoScraper.cs
- Microsoft.Playwright NuGet dependency
- DATA_SOURCE feature flag (branching removed from Program.cs)
- Chromium install steps from Dockerfile
- All apt-get system libs required by Chromium
- TIGO_PORTAL_URL and DATA_SOURCE rows from .env.example and README.md

The service is now single-path, HA-sourced, and measurably
smaller (container image drops by ~500MB)."
```

- [ ] **Step 17.14: Code review**

Dispatch `superpowers:code-reviewer` with spec Section 9.5 (Phase 5) as context. Walk the reviewer through an explicit checklist:

- [ ] `TigoScraper.cs` and `ITigoScraper.cs` no longer exist
- [ ] `src/SolarAnnounce/SolarAnnounce.csproj` has no `Microsoft.Playwright` PackageReference
- [ ] `Program.cs` has no `DATA_SOURCE` branching, no `ITigoScraper` references, and matches spec Section 4.4's straight-line pipeline
- [ ] `Dockerfile` has **none** of the following:
  - [ ] Any `FROM mcr.microsoft.com/playwright/*` line
  - [ ] Any `playwright.ps1 install` invocation
  - [ ] Any `--with-deps chromium` reference
  - [ ] Any `COPY --from=build /root/.cache/ms-playwright` line
  - [ ] Any `apt-get install` of Chromium's system deps — check against the current Dockerfile's install list: `libatk1.0-0`, `libatk-bridge2.0-0`, `libcups2`, `libdrm2`, `libxkbcommon0`, `libxcomposite1`, `libxdamage1`, `libxfixes3`, `libxrandr2`, `libgbm1`, `libpango-1.0-0`, `libcairo2`, `libasound2t64`, `libnspr4`, `libnss3`, `libxshmfence1`, `fonts-liberation` (all of these should be gone)
- [ ] `.env.example` no longer contains `TIGO_PORTAL_URL` or `DATA_SOURCE`
- [ ] `README.md` no longer lists `TIGO_PORTAL_URL` or `DATA_SOURCE` in its env-var table
- [ ] `CLAUDE.md` no longer mentions Tigo or Playwright (Task 14 should have already stripped these, but double-check)
- [ ] The scoped grep in Step 17.11 returned clean
- [ ] The commit in Step 17.13 only touches the files listed — no unrelated `Services/` changes bundled in

Fix any issues before proceeding to the merge.

---

### Task 18: Phase 6 — Merge to main

**Files:** none (git operation)

- [ ] **Step 18.1: Final full-suite verification**

```bash
dotnet test tests/SolarAnnounce.Tests/
dotnet build src/SolarAnnounce/SolarAnnounce.csproj
docker build -t solar-announce:final .
```

Expected: all green.

- [ ] **Step 18.2: Use the `superpowers:finishing-a-development-branch` skill**

Invoke that skill to choose the merge strategy (direct merge to main, PR, or squash-merge). The user's preference applies.

- [ ] **Step 18.3: After merge, clean up the worktree**

```bash
git worktree remove /Users/kmills/repos/containers/solar-announce-ha
git branch -d feature/ha-statistics-source  # or -D if it was merged-squashed and git thinks it's unmerged
```

- [ ] **Step 18.4: Verify deployment**

The deployed container should be running the HA-only image. Confirm with:

```bash
curl "http://localhost:8117/solarproduction"
```

Expected: plain-text kWh.

---

## Summary

18 tasks across 4 chunks, each with a code review checkpoint per the user's standing preference:

- **Chunk 1 (Tasks 1-4):** Worktree, ScottPlot, options records, result models
- **Chunk 2 (Tasks 5-9):** HA client interfaces, fixtures, transport, client implementation with happy path + edge cases
- **Chunk 3 (Tasks 10-12):** Chart renderer, SolarReport / EmailReporter refactor, endpoint wiring with DATA_SOURCE flag
- **Chunk 4 (Tasks 13-18):** Docker, docs, side-by-side verification, cutover, Tigo deletion, merge

The Tigo scraper stays fully functional from Task 1 through Task 16 so you can roll back at any point during verification. Only after you've trusted the HA path (Task 15's manual soak test and Task 16's cutover) does Task 17 delete the legacy code.
