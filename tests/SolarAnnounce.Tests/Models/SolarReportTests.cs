using Xunit;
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
