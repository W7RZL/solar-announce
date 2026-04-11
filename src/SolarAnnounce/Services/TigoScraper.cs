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

        // Wait for the Vue chart component to render
        var energyElement = page.Locator(".legend-row[data-series='0'] .legend-item-value");
        await energyElement.WaitForAsync(new LocatorWaitForOptions { Timeout = 30000 });

        // Check if report date is today — if Tigo shows yesterday, no data exists for today
        var dateElement = page.Locator("button.btn-link-success.px-1");

        string dateText = "";
        try
        {
            dateText = await dateElement.InnerTextAsync(new LocatorInnerTextOptions
            {
                Timeout = 5000
            });
        }
        catch (Exception)
        {
            Log.Warning("Could not find date element, proceeding anyway");
        }

        if (DateTime.TryParse(dateText, out var reportDate) && reportDate.Date < DateTime.Now.Date)
        {
            Log.Information("No report available for today (showing {ReportDate})", reportDate.Date);
            return new SolarReport("0kWh", DateOnly.FromDateTime(DateTime.Now), null);
        }

        // Screenshot the chart element
        byte[]? chartScreenshot = null;
        try
        {
            var chartElement = page.Locator(".chart-parent");
            await chartElement.WaitForAsync(new LocatorWaitForOptions { Timeout = 10000 });
            chartScreenshot = await chartElement.ScreenshotAsync();
            Log.Information("Chart screenshot captured");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to capture chart screenshot");
        }

        // Extract daily energy value
        var energyText = await energyElement.InnerTextAsync(new LocatorInnerTextOptions
        {
            Timeout = 10000
        });

        Log.Information("Daily energy: {Energy}", energyText);
        return new SolarReport(energyText, DateOnly.FromDateTime(DateTime.Now), chartScreenshot);
    }
}
