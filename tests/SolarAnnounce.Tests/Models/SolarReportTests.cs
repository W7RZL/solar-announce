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
