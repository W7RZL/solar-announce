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
    var runMode = (config["RUN_MODE"] ?? "normal").ToLowerInvariant();

    if (runMode is not "normal" and not "run-now" and not "dry-run")
        throw new InvalidOperationException($"Invalid RUN_MODE '{runMode}'. Must be normal, run-now, or dry-run.");

    Log.Information("Run mode: {RunMode}", runMode);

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

    if (runMode == "normal")
    {
        Log.Information("Waiting 60 seconds for startup...");
        await Task.Delay(TimeSpan.FromSeconds(60));
    }

    // Main loop
    while (true)
    {
        if (runMode == "normal")
            await scheduler.WaitForSunsetAsync();

        try
        {
            Log.Information("Scraping Tigo portal...");
            var report = await scraper.GetDailyReportAsync();
            Log.Information("Tigo reports: {DailyEnergy}", report.DailyEnergy);

            if (runMode == "dry-run")
            {
                Log.Information("[DRY-RUN] Would announce via Home Assistant");
                Log.Information("[DRY-RUN] Would email report to {Recipients}", string.Join(", ", emailRecipients));
            }
            else
            {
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
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Scraping failed");
        }

        if (runMode != "normal")
        {
            Log.Information("Single-run mode complete, exiting");
            break;
        }

        await scheduler.WaitForSunriseAsync();
    }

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
