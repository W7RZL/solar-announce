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
            Timezone: tz,
            CO2IntensitySensor: builder.Configuration["HA_SENSOR_CO2_INTENSITY"]);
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
        string? date = null,
        bool focus = false,
        CancellationToken cancellationToken = default) =>
    {
        // Parse optional date query parameter (YYYY-MM-DD). Invalid dates are
        // treated as "unobtainable." so an upstream automation with a broken
        // URL never gets a 500.
        DateOnly? targetDate = null;
        if (!string.IsNullOrWhiteSpace(date))
        {
            if (!DateOnly.TryParse(date, out var parsed))
            {
                Log.Warning("Invalid date query parameter: {Date}", date);
                return Results.Text("unobtainable.");
            }
            targetDate = parsed;
        }

        Log.Information(
            "Solar production requested (email={Email}, source={Source}, date={Date}, focus={Focus})",
            email, dataSource, targetDate?.ToString("yyyy-MM-dd") ?? "today", focus);

        SolarReport report;
        try
        {
            report = dataSource switch
            {
                "tigo" => await FetchTigoReportAsync(sp, cancellationToken),
                "ha" => await FetchHaReportAsync(sp, targetDate, focus, cancellationToken),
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

static async Task<SolarReport> FetchHaReportAsync(
    IServiceProvider sp,
    DateOnly? date,
    bool focus,
    CancellationToken ct)
{
    var client = sp.GetRequiredService<IHaStatisticsClient>();
    var renderer = sp.GetRequiredService<IChartRenderer>();
    var chartOptions = sp.GetRequiredService<ChartOptions>();
    var haOptions = sp.GetRequiredService<HaClientOptions>();

    var stats = await client.GetHourlyStatisticsAsync(date, ct);
    var dailyKwh = stats.SolarProduction.Sum(b => b.Kwh);
    var dailyEnergy = $"{dailyKwh:F2}kWh";

    int? firstHour = null;
    int? lastHour = null;
    if (focus)
    {
        (firstHour, lastHour) = ComputeFocusBounds(stats, haOptions.Timezone);
        Log.Information("Focus bounds: [{First}, {Last}]", firstHour, lastHour);
    }

    var chartPng = renderer.RenderDailyChart(stats, chartOptions, firstHour, lastHour);
    var lowCarbonText = stats.LowCarbonKwh is double lc
        ? $"{lc:F2}kWh"
        : null;
    return new SolarReport(dailyEnergy, stats.LocalDate, chartPng, lowCarbonText);
}

/// <summary>
/// Derives the X-axis window for the "focus" chart view:
///   first hour  = max(0, first_meaningful_solar_hour - 1)   — one hour before sunrise
///   last hour   = if stats.LocalDate is today, the current local hour
///                 else min(23, last_meaningful_solar_hour + 1)   — one hour after sunset
///
/// "Meaningful" means the bucket's Kwh exceeds a noise threshold. Solar-monitoring
/// integrations (like pwrview) report small non-zero values at night from
/// inverter standby, parasitic loads, and sensor floor noise — typically 5-30 Wh
/// per hour. A naive `> 0` test would make the focus window collapse to 0-23 on
/// every day. The threshold is 2% of the daily peak, floored at 50 Wh for low-peak
/// rainy days.
///
/// When the day has no meaningful solar data at all (before sunrise, or total
/// outage), falls back to a reasonable default of 0-23.
/// </summary>
static (int firstHour, int lastHour) ComputeFocusBounds(HaStatisticsResult stats, string timezone)
{
    var tz = TimeZoneInfo.FindSystemTimeZoneById(timezone);
    var nowLocal = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz);
    var todayLocal = DateOnly.FromDateTime(nowLocal.DateTime);
    var isToday = stats.LocalDate == todayLocal;

    var peakSolar = stats.SolarProduction.Count > 0
        ? stats.SolarProduction.Max(b => b.Kwh)
        : 0.0;
    var threshold = Math.Max(0.05, peakSolar * 0.02);

    // First meaningful solar hour
    var firstSolar = -1;
    foreach (var bucket in stats.SolarProduction)
    {
        if (bucket.Kwh > threshold)
        {
            firstSolar = bucket.HourStart.Hour;
            break;
        }
    }
    var firstHour = firstSolar >= 0 ? Math.Max(0, firstSolar - 1) : 0;

    // Last hour
    int lastHour;
    if (isToday)
    {
        lastHour = Math.Min(23, nowLocal.Hour);
    }
    else
    {
        // Walk the solar buckets in reverse to find the last meaningful one
        var lastSolar = -1;
        for (var i = stats.SolarProduction.Count - 1; i >= 0; i--)
        {
            if (stats.SolarProduction[i].Kwh > threshold)
            {
                lastSolar = stats.SolarProduction[i].HourStart.Hour;
                break;
            }
        }
        lastHour = lastSolar >= 0 ? Math.Min(23, lastSolar + 1) : 23;
    }

    if (lastHour < firstHour)
    {
        lastHour = firstHour;
    }
    return (firstHour, lastHour);
}
