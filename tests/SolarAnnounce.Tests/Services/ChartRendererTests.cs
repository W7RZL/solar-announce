using Microsoft.Extensions.Logging;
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
}
