namespace SolarAnnounce.Models;

public record SolarReport(string DailyEnergy, DateTime ReportDate, byte[]? ChartScreenshot)
{
    public bool HasProduction => !DailyEnergy.StartsWith("0");
}
