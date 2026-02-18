using Serilog;
using SolarAnnounce.Models;
using SolarAnnounce.Services;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog();

    var tigoUrl = builder.Configuration["TIGO_PORTAL_URL"]
        ?? throw new InvalidOperationException("TIGO_PORTAL_URL is required");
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

    builder.Services.AddTransient<ITigoScraper>(_ => new TigoScraper(tigoUrl));
    builder.Services.AddTransient<IEmailReporter>(_ =>
        new EmailReporter(smtpHost, smtpPort, smtpUser, smtpPassword, emailFrom, emailRecipients));

    var app = builder.Build();

    app.MapGet("/solarproduction", async (
        ITigoScraper scraper, IEmailReporter emailReporter,
        bool email = false, CancellationToken cancellationToken = default) =>
    {
        Log.Information("Solar production requested (email={Email})", email);

        SolarReport report;
        try
        {
            report = await scraper.GetDailyReportAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Scraping failed");
            return Results.Problem("Scraping failed", statusCode: 500);
        }

        Log.Information("Production: {Energy}", report.DailyEnergy);

        if (email)
        {
            try { await emailReporter.SendDailyReportAsync(report, cancellationToken); }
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
