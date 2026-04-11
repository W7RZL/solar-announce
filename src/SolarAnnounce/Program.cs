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
