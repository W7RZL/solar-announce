# Solar-Announce Modernization Implementation Plan

> **For Claude:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Rewrite the solar-announce container as a clean .NET 10 application with Playwright, MailKit, Home Assistant TTS, and environment-variable-based configuration suitable for a public GitHub repo.

**Architecture:** Single .NET 10 console project with DI-registered service classes (TigoScraper, HomeAssistantClient, EmailReporter, SolarScheduler). Main loop waits for sunset, scrapes, announces, emails, waits for sunrise, repeats. All secrets via environment variables loaded by docker-compose.

**Tech Stack:** .NET 10, Microsoft.Playwright, MailKit, Serilog, CoordinateSharp, Microsoft.Extensions.DependencyInjection, Microsoft.Extensions.Http, xUnit + NSubstitute for tests.

**Design doc:** `docs/plans/2026-02-17-modernization-design.md`

---

### Task 1: Initialize git repo and .gitignore

**Files:**
- Create: `.gitignore`

**Step 1: Initialize git repo**

Run: `cd /Users/kmills/containers/solar-announce && git init`

**Step 2: Create .gitignore**

```
# Build output
bin/
obj/
/src/**/publish/

# IDE
.vs/
.vscode/
*.user
*.suo

# Secrets - NEVER commit
.env
msmtprc
alexa-dotfiles/
postfix/sasl/

# OS
.DS_Store
Thumbs.db

# Playwright browsers (installed at build time)
playwright-browsers/
```

**Step 3: Commit**

```bash
git add .gitignore
git commit -m "chore: initialize repo with .gitignore"
```

---

### Task 2: Scaffold .NET 10 project with NuGet dependencies

**Files:**
- Create: `src/SolarAnnounce/SolarAnnounce.csproj`
- Create: `src/SolarAnnounce/Program.cs` (minimal placeholder)

**Step 1: Create project directory and .csproj**

```bash
mkdir -p src/SolarAnnounce
```

Create `src/SolarAnnounce/SolarAnnounce.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Playwright" Version="1.*" />
    <PackageReference Include="MailKit" Version="4.*" />
    <PackageReference Include="Serilog" Version="4.*" />
    <PackageReference Include="Serilog.Sinks.Console" Version="6.*" />
    <PackageReference Include="CoordinateSharp" Version="2.*" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.*" />
    <PackageReference Include="Microsoft.Extensions.Configuration" Version="10.*" />
    <PackageReference Include="Microsoft.Extensions.Configuration.EnvironmentVariables" Version="10.*" />
    <PackageReference Include="Microsoft.Extensions.Http" Version="10.*" />
  </ItemGroup>

</Project>
```

**Step 2: Create minimal Program.cs**

Create `src/SolarAnnounce/Program.cs`:

```csharp
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

Log.Information("SolarAnnounce starting...");
Log.Information("SolarAnnounce placeholder. Services will be wired in subsequent tasks.");
```

**Step 3: Verify it builds**

Run: `dotnet build src/SolarAnnounce/SolarAnnounce.csproj`
Expected: Build succeeded.

**Step 4: Commit**

```bash
git add src/SolarAnnounce/
git commit -m "chore: scaffold .NET 10 project with NuGet dependencies"
```

---

### Task 3: Scaffold test project

**Files:**
- Create: `tests/SolarAnnounce.Tests/SolarAnnounce.Tests.csproj`
- Create: `tests/SolarAnnounce.Tests/SmokeTest.cs`

**Step 1: Create test project**

```bash
mkdir -p tests/SolarAnnounce.Tests
```

Create `tests/SolarAnnounce.Tests/SolarAnnounce.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.*" />
    <PackageReference Include="xunit" Version="2.*" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.*" />
    <PackageReference Include="NSubstitute" Version="5.*" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="../../src/SolarAnnounce/SolarAnnounce.csproj" />
  </ItemGroup>

</Project>
```

**Step 2: Create smoke test**

Create `tests/SolarAnnounce.Tests/SmokeTest.cs`:

```csharp
namespace SolarAnnounce.Tests;

public class SmokeTest
{
    [Fact]
    public void TestProjectBuildsAndRuns()
    {
        Assert.True(true);
    }
}
```

**Step 3: Verify tests run**

Run: `dotnet test tests/SolarAnnounce.Tests/`
Expected: 1 test passed.

**Step 4: Commit**

```bash
git add tests/
git commit -m "chore: scaffold xUnit test project with NSubstitute"
```

---

### Task 4: SolarReport model

**Files:**
- Create: `src/SolarAnnounce/Models/SolarReport.cs`
- Create: `tests/SolarAnnounce.Tests/Models/SolarReportTests.cs`

**Step 1: Write the failing test**

Create `tests/SolarAnnounce.Tests/Models/SolarReportTests.cs`:

```csharp
using SolarAnnounce.Models;

namespace SolarAnnounce.Tests.Models;

public class SolarReportTests
{
    [Fact]
    public void SolarReport_WithScreenshot_HasScreenshot()
    {
        var screenshot = new byte[] { 0x89, 0x50, 0x4E, 0x47 }; // PNG magic bytes
        var report = new SolarReport("12.5kWh", new DateTime(2026, 2, 17), screenshot);

        Assert.Equal("12.5kWh", report.DailyEnergy);
        Assert.Equal(new DateTime(2026, 2, 17), report.ReportDate);
        Assert.NotNull(report.ChartScreenshot);
    }

    [Fact]
    public void SolarReport_WithoutScreenshot_HasNullScreenshot()
    {
        var report = new SolarReport("0kWh", new DateTime(2026, 2, 17), null);

        Assert.Equal("0kWh", report.DailyEnergy);
        Assert.Null(report.ChartScreenshot);
    }

    [Fact]
    public void SolarReport_HasProduction_ReturnsTrueWhenNonZero()
    {
        var report = new SolarReport("12.5kWh", new DateTime(2026, 2, 17), new byte[] { 1 });
        Assert.True(report.HasProduction);
    }

    [Fact]
    public void SolarReport_HasProduction_ReturnsFalseWhenZero()
    {
        var report = new SolarReport("0kWh", new DateTime(2026, 2, 17), null);
        Assert.False(report.HasProduction);
    }
}
```

**Step 2: Run test to verify it fails**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~SolarReportTests"`
Expected: FAIL — `SolarAnnounce.Models.SolarReport` not found.

**Step 3: Write the implementation**

Create `src/SolarAnnounce/Models/SolarReport.cs`:

```csharp
namespace SolarAnnounce.Models;

public record SolarReport(string DailyEnergy, DateTime ReportDate, byte[]? ChartScreenshot)
{
    public bool HasProduction => !DailyEnergy.StartsWith("0");
}
```

**Step 4: Run tests to verify they pass**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~SolarReportTests"`
Expected: 4 tests passed.

**Step 5: Commit**

```bash
git add src/SolarAnnounce/Models/ tests/SolarAnnounce.Tests/Models/
git commit -m "feat: add SolarReport model with HasProduction property"
```

---

### Task 5: SolarScheduler — sunrise/sunset calculation

**Files:**
- Create: `src/SolarAnnounce/Services/ISolarScheduler.cs`
- Create: `src/SolarAnnounce/Services/SolarScheduler.cs`
- Create: `tests/SolarAnnounce.Tests/Services/SolarSchedulerTests.cs`

**Step 1: Write the failing tests**

Create `tests/SolarAnnounce.Tests/Services/SolarSchedulerTests.cs`:

```csharp
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class SolarSchedulerTests
{
    // Bellingham, WA coordinates (from original app)
    private const double Latitude = 48.7837;
    private const double Longitude = -122.4130;
    private const double SunsetOffset = -1.5;

    [Fact]
    public void GetNextSunset_ReturnsFutureTime()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        var now = DateTime.Now;

        DateTime sunset = scheduler.GetNextSunset(now);

        Assert.True(sunset > now, $"Expected sunset {sunset} to be after {now}");
    }

    [Fact]
    public void GetNextSunrise_ReturnsFutureTime()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        var now = DateTime.Now;

        DateTime sunrise = scheduler.GetNextSunrise(now);

        Assert.True(sunrise > now, $"Expected sunrise {sunrise} to be after {now}");
    }

    [Fact]
    public void GetNextSunset_WhenSunsetAlreadyPassed_ReturnsTomorrow()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        // Use 11:59 PM — sunset has definitely passed
        var lateNight = DateTime.Today.AddHours(23).AddMinutes(59);

        DateTime sunset = scheduler.GetNextSunset(lateNight);

        Assert.True(sunset.Date > lateNight.Date,
            $"Expected sunset date {sunset.Date} to be after {lateNight.Date}");
    }

    [Fact]
    public void GetNextSunrise_WhenSunriseAlreadyPassed_ReturnsTomorrow()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        // Use noon — sunrise has definitely passed
        var noon = DateTime.Today.AddHours(12);

        DateTime sunrise = scheduler.GetNextSunrise(noon);

        Assert.True(sunrise > noon,
            $"Expected sunrise {sunrise} to be after {noon}");
    }
}
```

**Step 2: Run tests to verify they fail**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~SolarSchedulerTests"`
Expected: FAIL — `SolarAnnounce.Services.SolarScheduler` not found.

**Step 3: Create the interface**

Create `src/SolarAnnounce/Services/ISolarScheduler.cs`:

```csharp
namespace SolarAnnounce.Services;

public interface ISolarScheduler
{
    DateTime GetNextSunset(DateTime afterTime);
    DateTime GetNextSunrise(DateTime afterTime);
    Task WaitForSunsetAsync(CancellationToken cancellationToken = default);
    Task WaitForSunriseAsync(CancellationToken cancellationToken = default);
}
```

**Step 4: Implement SolarScheduler**

Create `src/SolarAnnounce/Services/SolarScheduler.cs`:

```csharp
using CoordinateSharp;
using Serilog;

namespace SolarAnnounce.Services;

public class SolarScheduler : ISolarScheduler
{
    private readonly double _latitude;
    private readonly double _longitude;
    private readonly double _sunsetOffset;

    public SolarScheduler(double latitude, double longitude, double sunsetOffset)
    {
        _latitude = latitude;
        _longitude = longitude;
        _sunsetOffset = sunsetOffset;
    }

    public DateTime GetNextSunset(DateTime afterTime)
    {
        // Try today first
        var coord = new Coordinate(_latitude, _longitude, afterTime);
        var sunset = coord.CelestialInfo.SunSet;

        if (sunset.HasValue)
        {
            // Adjust for offset angle — approximate minutes per degree at this latitude
            var adjusted = sunset.Value.ToLocalTime().AddMinutes(Math.Abs(_sunsetOffset) * 4);
            if (adjusted > afterTime)
                return adjusted;
        }

        // Sunset already passed today, get tomorrow's
        var tomorrow = afterTime.Date.AddDays(1);
        coord = new Coordinate(_latitude, _longitude, tomorrow);
        sunset = coord.CelestialInfo.SunSet;

        if (!sunset.HasValue)
            throw new InvalidOperationException($"Could not calculate sunset for {tomorrow:d}");

        return sunset.Value.ToLocalTime().AddMinutes(Math.Abs(_sunsetOffset) * 4);
    }

    public DateTime GetNextSunrise(DateTime afterTime)
    {
        // Try today first
        var coord = new Coordinate(_latitude, _longitude, afterTime);
        var sunrise = coord.CelestialInfo.SunRise;

        if (sunrise.HasValue && sunrise.Value.ToLocalTime() > afterTime)
            return sunrise.Value.ToLocalTime();

        // Sunrise already passed today, get tomorrow's
        var tomorrow = afterTime.Date.AddDays(1);
        coord = new Coordinate(_latitude, _longitude, tomorrow);
        sunrise = coord.CelestialInfo.SunRise;

        if (!sunrise.HasValue)
            throw new InvalidOperationException($"Could not calculate sunrise for {tomorrow:d}");

        return sunrise.Value.ToLocalTime();
    }

    public async Task WaitForSunsetAsync(CancellationToken cancellationToken = default)
    {
        var sunset = GetNextSunset(DateTime.Now);
        var delay = sunset - DateTime.Now;

        if (delay > TimeSpan.Zero)
        {
            Log.Information("Waiting for sunset at {SunsetTime} ({Delay} from now)", sunset, delay);
            await Task.Delay(delay, cancellationToken);
        }
    }

    public async Task WaitForSunriseAsync(CancellationToken cancellationToken = default)
    {
        var sunrise = GetNextSunrise(DateTime.Now);
        var delay = sunrise - DateTime.Now;

        if (delay > TimeSpan.Zero)
        {
            Log.Information("Waiting for sunrise at {SunriseTime} ({Delay} from now)", sunrise, delay);
            await Task.Delay(delay, cancellationToken);
        }
    }
}
```

**Step 5: Run tests to verify they pass**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~SolarSchedulerTests"`
Expected: 4 tests passed.

**Step 6: Commit**

```bash
git add src/SolarAnnounce/Services/ISolarScheduler.cs src/SolarAnnounce/Services/SolarScheduler.cs tests/SolarAnnounce.Tests/Services/
git commit -m "feat: add SolarScheduler with CoordinateSharp sunrise/sunset calculation"
```

---

### Task 6: HomeAssistantClient — TTS announcements

**Files:**
- Create: `src/SolarAnnounce/Services/IHomeAssistantClient.cs`
- Create: `src/SolarAnnounce/Services/HomeAssistantClient.cs`
- Create: `tests/SolarAnnounce.Tests/Services/HomeAssistantClientTests.cs`

**Step 1: Write the failing tests**

Create `tests/SolarAnnounce.Tests/Services/HomeAssistantClientTests.cs`:

```csharp
using System.Net;
using System.Text.Json;
using NSubstitute;
using SolarAnnounce.Models;
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class HomeAssistantClientTests
{
    private const string BaseUrl = "http://ha.local:8123/api";
    private const string ApiKey = "test-api-key";
    private static readonly string[] Entities = ["media_player.living_room", "media_player.bedroom"];

    [Fact]
    public async Task AnnounceSolarProduction_WithProduction_SendsCorrectMessage()
    {
        var handler = new FakeHttpMessageHandler(HttpStatusCode.OK);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) };
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("HomeAssistant").Returns(httpClient);

        var client = new HomeAssistantClient(factory, BaseUrl, ApiKey, Entities);
        var report = new SolarReport("12.5kWh", new DateTime(2026, 2, 17), new byte[] { 1 });

        await client.AnnounceSolarProductionAsync(report);

        Assert.Equal(Entities.Length, handler.Requests.Count);
        var body = handler.RequestBodies[0];
        Assert.Contains("12.5kWh", body);
        Assert.Contains("media_player.living_room", body);
    }

    [Fact]
    public async Task AnnounceSolarProduction_ZeroProduction_SendsDisappointedMessage()
    {
        var handler = new FakeHttpMessageHandler(HttpStatusCode.OK);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) };
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("HomeAssistant").Returns(httpClient);

        var client = new HomeAssistantClient(factory, BaseUrl, ApiKey, Entities);
        var report = new SolarReport("0kWh", new DateTime(2026, 2, 17), null);

        await client.AnnounceSolarProductionAsync(report);

        var body = handler.RequestBodies[0];
        Assert.Contains("zero", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnnounceSolarProduction_SetsAuthorizationHeader()
    {
        var handler = new FakeHttpMessageHandler(HttpStatusCode.OK);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) };
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("HomeAssistant").Returns(httpClient);

        var client = new HomeAssistantClient(factory, BaseUrl, ApiKey, Entities);
        var report = new SolarReport("5kWh", new DateTime(2026, 2, 17), new byte[] { 1 });

        await client.AnnounceSolarProductionAsync(report);

        var authHeader = handler.Requests[0].Headers.Authorization;
        Assert.NotNull(authHeader);
        Assert.Equal("Bearer", authHeader!.Scheme);
        Assert.Equal(ApiKey, authHeader.Parameter);
    }
}

/// <summary>
/// Test double that captures HTTP requests for assertion.
/// </summary>
public class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _statusCode;
    public List<HttpRequestMessage> Requests { get; } = [];
    public List<string> RequestBodies { get; } = [];

    public FakeHttpMessageHandler(HttpStatusCode statusCode)
    {
        _statusCode = statusCode;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (request.Content != null)
            RequestBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        return new HttpResponseMessage(_statusCode);
    }
}
```

**Step 2: Run tests to verify they fail**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~HomeAssistantClientTests"`
Expected: FAIL — `SolarAnnounce.Services.HomeAssistantClient` not found.

**Step 3: Create the interface**

Create `src/SolarAnnounce/Services/IHomeAssistantClient.cs`:

```csharp
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface IHomeAssistantClient
{
    Task AnnounceSolarProductionAsync(SolarReport report, CancellationToken cancellationToken = default);
}
```

**Step 4: Implement HomeAssistantClient**

Create `src/SolarAnnounce/Services/HomeAssistantClient.cs`:

```csharp
using System.Text;
using System.Text.Json;
using Serilog;
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public class HomeAssistantClient : IHomeAssistantClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly string[] _ttsEntities;

    public HomeAssistantClient(
        IHttpClientFactory httpClientFactory,
        string baseUrl,
        string apiKey,
        string[] ttsEntities)
    {
        _httpClientFactory = httpClientFactory;
        _baseUrl = baseUrl.TrimEnd('/');
        _apiKey = apiKey;
        _ttsEntities = ttsEntities;
    }

    public async Task AnnounceSolarProductionAsync(SolarReport report, CancellationToken cancellationToken = default)
    {
        var message = report.HasProduction
            ? $"Solar production today was {report.DailyEnergy}"
            : "Bummer. Solar production today was a big fat zero.";

        foreach (var entity in _ttsEntities)
        {
            try
            {
                var client = _httpClientFactory.CreateClient("HomeAssistant");
                var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{_baseUrl}/services/tts/google_cloud_say");
                request.Headers.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);

                var payload = JsonSerializer.Serialize(new
                {
                    entity_id = entity,
                    message
                });
                request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                var response = await client.SendAsync(request, cancellationToken);
                Log.Information("TTS announcement to {Entity}: {StatusCode}", entity, response.StatusCode);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to announce to {Entity}", entity);
            }
        }
    }
}
```

**Step 5: Run tests to verify they pass**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~HomeAssistantClientTests"`
Expected: 3 tests passed.

**Step 6: Commit**

```bash
git add src/SolarAnnounce/Services/IHomeAssistantClient.cs src/SolarAnnounce/Services/HomeAssistantClient.cs tests/SolarAnnounce.Tests/Services/HomeAssistantClientTests.cs
git commit -m "feat: add HomeAssistantClient for TTS announcements via REST API"
```

---

### Task 7: EmailReporter — MailKit SMTP with attachments

**Files:**
- Create: `src/SolarAnnounce/Services/IEmailReporter.cs`
- Create: `src/SolarAnnounce/Services/EmailReporter.cs`
- Create: `tests/SolarAnnounce.Tests/Services/EmailReporterTests.cs`

**Step 1: Write the failing tests**

These tests verify MimeMessage construction without actually sending email.

Create `tests/SolarAnnounce.Tests/Services/EmailReporterTests.cs`:

```csharp
using SolarAnnounce.Models;
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class EmailReporterTests
{
    private const string From = "solar@example.com";
    private static readonly string[] Recipients = ["user1@example.com", "user2@example.com"];

    [Fact]
    public void BuildMessage_WithProduction_AttachesChart()
    {
        var screenshot = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("12.5kWh", new DateTime(2026, 2, 17, 18, 0, 0), screenshot);

        var message = EmailReporter.BuildMessage(report, From, Recipients);

        Assert.Equal(From, message.From.Mailboxes.First().Address);
        Assert.Equal(2, message.To.Mailboxes.Count());
        Assert.Contains("12.5kWh", message.TextBody);
        Assert.Contains("February", message.Subject);
        // Should have attachment
        Assert.True(message.Attachments.Any(), "Expected chart attachment");
    }

    [Fact]
    public void BuildMessage_ZeroProduction_NoAttachment()
    {
        var report = new SolarReport("0kWh", new DateTime(2026, 2, 17, 18, 0, 0), null);

        var message = EmailReporter.BuildMessage(report, From, Recipients);

        Assert.Contains("0kWh", message.TextBody);
        Assert.False(message.Attachments.Any(), "Expected no attachment for zero production");
    }

    [Fact]
    public void BuildMessage_SubjectContainsDateAndDay()
    {
        var report = new SolarReport("8kWh", new DateTime(2026, 2, 17, 18, 0, 0), new byte[] { 1 });

        var message = EmailReporter.BuildMessage(report, From, Recipients);

        Assert.Contains("Tuesday", message.Subject);
        Assert.Contains("February 17", message.Subject);
    }
}
```

**Step 2: Run tests to verify they fail**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~EmailReporterTests"`
Expected: FAIL — `SolarAnnounce.Services.EmailReporter` not found.

**Step 3: Create the interface**

Create `src/SolarAnnounce/Services/IEmailReporter.cs`:

```csharp
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface IEmailReporter
{
    Task SendDailyReportAsync(SolarReport report, CancellationToken cancellationToken = default);
}
```

**Step 4: Implement EmailReporter**

Create `src/SolarAnnounce/Services/EmailReporter.cs`:

```csharp
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Serilog;
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public class EmailReporter : IEmailReporter
{
    private readonly string _smtpHost;
    private readonly int _smtpPort;
    private readonly string _smtpUser;
    private readonly string _smtpPassword;
    private readonly string _fromAddress;
    private readonly string[] _recipients;

    public EmailReporter(
        string smtpHost, int smtpPort, string smtpUser, string smtpPassword,
        string fromAddress, string[] recipients)
    {
        _smtpHost = smtpHost;
        _smtpPort = smtpPort;
        _smtpUser = smtpUser;
        _smtpPassword = smtpPassword;
        _fromAddress = fromAddress;
        _recipients = recipients;
    }

    public static MimeMessage BuildMessage(SolarReport report, string from, string[] recipients)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(from));
        foreach (var recipient in recipients)
            message.To.Add(MailboxAddress.Parse(recipient));

        message.Subject = $"Solar Production for {report.ReportDate:dddd MMMM dd}";

        var builder = new BodyBuilder
        {
            TextBody = $"Solar Production: {report.DailyEnergy}"
        };

        if (report.HasProduction && report.ChartScreenshot is not null)
        {
            builder.Attachments.Add("solarchart.png", report.ChartScreenshot,
                new ContentType("image", "png"));
        }

        message.Body = builder.ToMessageBody();
        return message;
    }

    public async Task SendDailyReportAsync(SolarReport report, CancellationToken cancellationToken = default)
    {
        var message = BuildMessage(report, _fromAddress, _recipients);

        using var client = new SmtpClient();
        await client.ConnectAsync(_smtpHost, _smtpPort, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(_smtpUser, _smtpPassword, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);

        Log.Information("Email sent to {Recipients}: {Subject}", _recipients, message.Subject);
    }
}
```

**Step 5: Run tests to verify they pass**

Run: `dotnet test tests/SolarAnnounce.Tests/ --filter "FullyQualifiedName~EmailReporterTests"`
Expected: 3 tests passed.

**Step 6: Commit**

```bash
git add src/SolarAnnounce/Services/IEmailReporter.cs src/SolarAnnounce/Services/EmailReporter.cs tests/SolarAnnounce.Tests/Services/EmailReporterTests.cs
git commit -m "feat: add EmailReporter with MailKit SMTP and chart attachment support"
```

---

### Task 8: TigoScraper — Playwright browser automation

**Files:**
- Create: `src/SolarAnnounce/Services/ITigoScraper.cs`
- Create: `src/SolarAnnounce/Services/TigoScraper.cs`

This service is integration-tested manually (it requires a running Tigo portal). No unit tests — the Playwright interactions are the entirety of the logic.

**Step 1: Create the interface**

Create `src/SolarAnnounce/Services/ITigoScraper.cs`:

```csharp
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface ITigoScraper
{
    Task<SolarReport> GetDailyReportAsync(CancellationToken cancellationToken = default);
}
```

**Step 2: Implement TigoScraper**

Create `src/SolarAnnounce/Services/TigoScraper.cs`:

```csharp
using Microsoft.Playwright;
using Serilog;
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public class TigoScraper : ITigoScraper
{
    private readonly string _portalUrl;

    public TigoScraper(string portalUrl)
    {
        _portalUrl = portalUrl;
    }

    public async Task<SolarReport> GetDailyReportAsync(CancellationToken cancellationToken = default)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1400, Height = 960 }
        });

        Log.Information("Navigating to {Url}", _portalUrl);
        await page.GotoAsync(_portalUrl, new PageGotoOptions
        {
            WaitUntil = WaitUntilState.NetworkIdle
        });

        // Check if report date is today — if Tigo shows yesterday, no data exists for today
        var dateButton = page.Locator("button").Filter(new LocatorFilterOptions
        {
            HasText = DateTime.Now.ToString("M/d/yyyy")
        }).First;

        // Try to find today's date element in the date navigation area
        var dateElement = page.Locator(
            "xpath=/html/body/div/div[1]/div/div/div/div[1]/div/div[1]/div[4]/button[2]");

        string dateText = "";
        try
        {
            dateText = await dateElement.InnerTextAsync(new LocatorInnerTextOptions
            {
                Timeout = 5000
            });
        }
        catch (TimeoutException)
        {
            Log.Warning("Could not find date element, proceeding anyway");
        }

        if (DateTime.TryParse(dateText, out var reportDate) && reportDate.Date < DateTime.Now.Date)
        {
            Log.Information("No report available for today (showing {ReportDate})", reportDate.Date);
            return new SolarReport("0kWh", DateTime.Now.Date, null);
        }

        // Screenshot the chart element
        byte[]? chartScreenshot = null;
        try
        {
            var chartElement = page.Locator("#system-chart > div:nth-child(2) > div:first-child");
            await chartElement.WaitForAsync(new LocatorWaitForOptions { Timeout = 10000 });
            chartScreenshot = await chartElement.ScreenshotAsync();
            Log.Information("Chart screenshot captured");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to capture chart screenshot");
        }

        // Extract daily energy value
        var energyElement = page.Locator(
            "xpath=/html/body/div[1]/div/div/div/div/div[2]/div/div[2]/div[2]/div[1]/span[2]");
        var energyText = await energyElement.InnerTextAsync(new LocatorInnerTextOptions
        {
            Timeout = 10000
        });

        Log.Information("Daily energy: {Energy}", energyText);
        return new SolarReport(energyText, DateTime.Now.Date, chartScreenshot);
    }
}
```

**Step 3: Verify it builds**

Run: `dotnet build src/SolarAnnounce/SolarAnnounce.csproj`
Expected: Build succeeded.

**Step 4: Commit**

```bash
git add src/SolarAnnounce/Services/ITigoScraper.cs src/SolarAnnounce/Services/TigoScraper.cs
git commit -m "feat: add TigoScraper with Playwright headless browser automation"
```

---

### Task 9: Program.cs — wire DI and main loop

**Files:**
- Modify: `src/SolarAnnounce/Program.cs`

**Step 1: Implement the full Program.cs**

Replace `src/SolarAnnounce/Program.cs` with:

```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using SolarAnnounce.Services;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    Log.Information("SolarAnnounce starting");

    var config = new ConfigurationBuilder()
        .AddEnvironmentVariables()
        .Build();

    // Read configuration
    var tigoUrl = config["TIGO_PORTAL_URL"]
        ?? throw new InvalidOperationException("TIGO_PORTAL_URL is required");
    var haBaseUrl = config["HA_BASE_URL"]
        ?? throw new InvalidOperationException("HA_BASE_URL is required");
    var haApiKey = config["HA_API_KEY"]
        ?? throw new InvalidOperationException("HA_API_KEY is required");
    var haEntities = (config["HA_TTS_ENTITIES"]
        ?? throw new InvalidOperationException("HA_TTS_ENTITIES is required"))
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var smtpHost = config["SMTP_HOST"]
        ?? throw new InvalidOperationException("SMTP_HOST is required");
    var smtpPort = int.Parse(config["SMTP_PORT"] ?? "587");
    var smtpUser = config["SMTP_USER"]
        ?? throw new InvalidOperationException("SMTP_USER is required");
    var smtpPassword = config["SMTP_PASSWORD"]
        ?? throw new InvalidOperationException("SMTP_PASSWORD is required");
    var emailFrom = config["EMAIL_FROM"]
        ?? throw new InvalidOperationException("EMAIL_FROM is required");
    var emailRecipients = (config["EMAIL_RECIPIENTS"]
        ?? throw new InvalidOperationException("EMAIL_RECIPIENTS is required"))
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var latitude = double.Parse(config["SOLAR_LATITUDE"]
        ?? throw new InvalidOperationException("SOLAR_LATITUDE is required"));
    var longitude = double.Parse(config["SOLAR_LONGITUDE"]
        ?? throw new InvalidOperationException("SOLAR_LONGITUDE is required"));
    var sunsetOffset = double.Parse(config["SOLAR_SUNSET_OFFSET"] ?? "-1.5");

    // Register services
    var services = new ServiceCollection();
    services.AddHttpClient("HomeAssistant");
    services.AddSingleton<ISolarScheduler>(new SolarScheduler(latitude, longitude, sunsetOffset));
    services.AddSingleton<ITigoScraper>(new TigoScraper(tigoUrl));
    services.AddSingleton<IHomeAssistantClient>(sp =>
        new HomeAssistantClient(sp.GetRequiredService<IHttpClientFactory>(), haBaseUrl, haApiKey, haEntities));
    services.AddSingleton<IEmailReporter>(
        new EmailReporter(smtpHost, smtpPort, smtpUser, smtpPassword, emailFrom, emailRecipients));

    var provider = services.BuildServiceProvider();
    var scheduler = provider.GetRequiredService<ISolarScheduler>();
    var scraper = provider.GetRequiredService<ITigoScraper>();
    var homeAssistant = provider.GetRequiredService<IHomeAssistantClient>();
    var emailReporter = provider.GetRequiredService<IEmailReporter>();

    // Install Playwright browsers
    Log.Information("Ensuring Playwright browsers are installed");
    Microsoft.Playwright.Program.Main(["install", "--with-deps", "chromium"]);

    Log.Information("Waiting 60 seconds for startup...");
    await Task.Delay(TimeSpan.FromSeconds(60));

    // Main loop
    while (true)
    {
        await scheduler.WaitForSunsetAsync();

        try
        {
            Log.Information("Scraping Tigo portal...");
            var report = await scraper.GetDailyReportAsync();
            Log.Information("Tigo reports: {DailyEnergy}", report.DailyEnergy);

            try
            {
                await homeAssistant.AnnounceSolarProductionAsync(report);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Home Assistant announcement failed");
            }

            try
            {
                await emailReporter.SendDailyReportAsync(report);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Email report failed");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Scraping failed");
        }

        await scheduler.WaitForSunriseAsync();
    }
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
```

**Step 2: Verify it builds**

Run: `dotnet build src/SolarAnnounce/SolarAnnounce.csproj`
Expected: Build succeeded.

**Step 3: Run all tests to make sure nothing broke**

Run: `dotnet test tests/SolarAnnounce.Tests/`
Expected: All tests pass.

**Step 4: Commit**

```bash
git add src/SolarAnnounce/Program.cs
git commit -m "feat: wire DI container and main sunset/scrape/announce/email loop"
```

---

### Task 10: Dockerfile — multi-stage build

**Files:**
- Create: `Dockerfile.new` (will replace old `Dockerfile` after verification)

**Step 1: Create the new Dockerfile**

Create `Dockerfile.new` at the repo root:

```dockerfile
# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/SolarAnnounce/SolarAnnounce.csproj ./SolarAnnounce/
RUN dotnet restore SolarAnnounce/SolarAnnounce.csproj
COPY src/SolarAnnounce/ ./SolarAnnounce/
RUN dotnet publish SolarAnnounce/SolarAnnounce.csproj -c Release -o /app

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app

# Playwright requires these system dependencies for Chromium
RUN apt-get update && apt-get install -y --no-install-recommends \
    libatk1.0-0 \
    libatk-bridge2.0-0 \
    libcups2 \
    libdrm2 \
    libxkbcommon0 \
    libxcomposite1 \
    libxdamage1 \
    libxfixes3 \
    libxrandr2 \
    libgbm1 \
    libpango-1.0-0 \
    libcairo2 \
    libasound2 \
    libnspr4 \
    libnss3 \
    libxshmfence1 \
    fonts-liberation \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .

# Install Playwright Chromium browser
RUN dotnet SolarAnnounce.dll install-browsers 2>/dev/null; \
    dotnet tool install --global Microsoft.Playwright.CLI || true
ENV PATH="${PATH}:/root/.dotnet/tools"
RUN playwright install --with-deps chromium || true

ENV TZ=America/Los_Angeles
ENTRYPOINT ["dotnet", "SolarAnnounce.dll"]
```

Note: The exact Playwright installation approach may need adjustment during testing. The `install --with-deps` flag handles most system deps, but the explicit `apt-get` above provides a fallback.

**Step 2: Replace old Dockerfile**

```bash
mv Dockerfile Dockerfile.old
mv Dockerfile.new Dockerfile
```

**Step 3: Commit**

```bash
git add Dockerfile
git commit -m "feat: add multi-stage Dockerfile for .NET 10 with Playwright Chromium"
```

---

### Task 11: docker-compose.yml and .env.example

**Files:**
- Create: `docker-compose.yml`
- Create: `.env.example`

**Step 1: Create docker-compose.yml**

```yaml
services:
  solar-announce:
    build: .
    env_file: .env
    restart: unless-stopped
    container_name: solar-announce
```

**Step 2: Create .env.example**

```bash
# Tigo Energy portal
TIGO_PORTAL_URL=https://smart.tigoenergy.com/p/YOUR_SYSTEM/system/charts

# Home Assistant
HA_BASE_URL=http://your-ha-instance:8123/api
HA_API_KEY=your-long-lived-access-token
HA_TTS_ENTITIES=media_player.living_room,media_player.bedroom

# Email (SMTP)
SMTP_HOST=smtp.mail.me.com
SMTP_PORT=587
SMTP_USER=your-email@icloud.com
SMTP_PASSWORD=your-app-specific-password
EMAIL_FROM=your-sender@example.com
EMAIL_RECIPIENTS=user1@example.com,user2@example.com

# Solar location
SOLAR_LATITUDE=48.7837
SOLAR_LONGITUDE=-122.4130
SOLAR_SUNSET_OFFSET=-1.5
```

**Step 3: Commit**

```bash
git add docker-compose.yml .env.example
git commit -m "feat: add docker-compose.yml and .env.example configuration template"
```

---

### Task 12: Clean up old files and update CLAUDE.md

**Files:**
- Remove: `Dockerfile.old`, `solar-announce.sh`, `alexa_rc.sh`, `sunwait`, `msmtprc`, `muttrc`, `mailname`, `solar-announce.sln`, `tigo-scraper/` (old code), `postfix/`, `alexa-dotfiles/`
- Modify: `CLAUDE.md`
- Remove: `tests/SolarAnnounce.Tests/SmokeTest.cs` (no longer needed)

**Step 1: Remove old files**

```bash
git rm Dockerfile.old solar-announce.sh alexa_rc.sh sunwait muttrc mailname solar-announce.sln
git rm -r tigo-scraper/
git rm -r postfix/
git rm -r alexa-dotfiles/
rm -f msmtprc  # already in .gitignore, just delete from disk
```

Note: `msmtprc` contains a real iCloud app password. If it was ever committed, the password should be rotated. The `.gitignore` already excludes it from future commits.

**Step 2: Remove smoke test**

```bash
git rm tests/SolarAnnounce.Tests/SmokeTest.cs
```

**Step 3: Update CLAUDE.md**

Replace `CLAUDE.md` contents with the updated version reflecting the new architecture:

```markdown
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
```

**Step 4: Run all tests one final time**

Run: `dotnet test tests/SolarAnnounce.Tests/`
Expected: All tests pass (10 total: 4 SolarReport + 4 SolarScheduler + 3 HomeAssistantClient + 3 EmailReporter - 1 removed smoke = 13 tests).

**Step 5: Commit**

```bash
git add -A
git commit -m "chore: remove legacy files, update CLAUDE.md for new architecture"
```

---

### Task 13: Final verification — Docker build

**Step 1: Build the Docker image**

Run: `docker build -t solar-announce .`
Expected: Build succeeds (may take a few minutes for Playwright browser install).

**Step 2: Verify environment variable validation**

Run: `docker run --rm solar-announce`
Expected: Fails immediately with "TIGO_PORTAL_URL is required" (confirming env var validation works).

**Step 3: Commit any fixes if needed**

If the Docker build required adjustments (e.g. Playwright deps), fix and commit:

```bash
git add -A
git commit -m "fix: adjust Dockerfile for Playwright runtime dependencies"
```

---

Plan complete and saved to `docs/plans/2026-02-17-modernization-plan.md`. Two execution options:

**1. Subagent-Driven (this session)** — I dispatch a fresh subagent per task, review between tasks, fast iteration

**2. Parallel Session (separate)** — Open new session with executing-plans, batch execution with checkpoints

Which approach?
