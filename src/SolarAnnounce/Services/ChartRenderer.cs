using Microsoft.Extensions.Logging;
using ScottPlot;
using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public sealed class ChartRenderer : IChartRenderer
{
    // Muted, email-friendly colors matching HA Energy dashboard palette
    private static readonly Color SolarColor = Color.FromHex("#E38B27");    // orange
    private static readonly Color ImportColor = Color.FromHex("#3A7EB5");   // blue
    private static readonly Color ExportColor = Color.FromHex("#8E6FB8");   // purple

    private readonly ILogger<ChartRenderer>? _logger;

    public ChartRenderer()
    {
        _logger = null;
    }

    public ChartRenderer(ILogger<ChartRenderer>? logger)
    {
        _logger = logger;
    }

    public byte[] RenderDailyChart(
        HaStatisticsResult stats,
        ChartOptions options,
        int? firstHourToShow = null,
        int? lastHourToShow = null)
    {
        var plot = new Plot();

        // Build hour-indexed arrays (0-23). Missing hours = 0.
        var solarByHour = ToHourArray(stats.SolarProduction);
        var importByHour = ToHourArray(stats.GridImport);
        var exportByHour = ToHourArray(stats.GridExport);

        WarnOnClip(stats.SolarProduction, options);
        WarnOnClip(stats.GridImport, options);
        WarnOnClipNegative(stats.GridExport, options);

        // Positive stack: solar base, import stacked on top.
        var solarBars = new List<Bar>();
        var importBars = new List<Bar>();
        var exportBars = new List<Bar>();
        for (int h = 0; h < 24; h++)
        {
            solarBars.Add(new Bar { Position = h, Value = solarByHour[h], FillColor = SolarColor });
            importBars.Add(new Bar
            {
                Position = h,
                ValueBase = solarByHour[h],
                Value = solarByHour[h] + importByHour[h],
                FillColor = ImportColor,
            });
            // Export is negative
            exportBars.Add(new Bar { Position = h, Value = -exportByHour[h], FillColor = ExportColor });
        }

        var solarPlot = plot.Add.Bars(solarBars);
        solarPlot.LegendText = "Solar production";
        var importPlot = plot.Add.Bars(importBars);
        importPlot.LegendText = "Grid import";
        var exportPlot = plot.Add.Bars(exportBars);
        exportPlot.LegendText = "Grid export";

        // Fixed Y bounds — no auto-scaling
        plot.Axes.SetLimitsY(options.YAxisMinKwh, options.YAxisMaxKwh);

        // X bounds: default to full day, narrow if caller provided focus bounds.
        var xLeft = (firstHourToShow ?? 0) - 0.5;
        var xRight = (lastHourToShow ?? 23) + 0.5;
        if (xRight <= xLeft)
        {
            // Degenerate focus window — fall back to full day.
            xLeft = -0.5;
            xRight = 23.5;
        }
        plot.Axes.SetLimitsX(xLeft, xRight);

        plot.Title($"Solar Production for {stats.LocalDate:dddd MMMM dd}");
        plot.YLabel("kWh");
        plot.XLabel("Hour of day");

        // Force integer-only X ticks (0, 1, 2, ..., 23) regardless of the
        // visible range. Otherwise ScottPlot's auto-tick-generator picks
        // 0.5 increments when the focus window is narrow (e.g. 5.5–19.5),
        // producing confusing "6.5", "7.5" labels for what's supposed to
        // be an hour-of-day axis.
        var hourTicks = Enumerable.Range(0, 24)
            .Select(h => new Tick(h, h.ToString()))
            .ToArray();
        plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericManual(hourTicks);

        plot.ShowLegend(Alignment.LowerCenter);

        // Light-mode styling
        plot.FigureBackground.Color = Color.FromHex("#FFFFFF");
        plot.DataBackground.Color = Color.FromHex("#FAFAFA");

        var image = plot.GetImage(options.WidthPixels, options.HeightPixels);
        return image.GetImageBytes(ImageFormat.Png);
    }

    private static double[] ToHourArray(IReadOnlyList<HourlyBucket> buckets)
    {
        var arr = new double[24];
        foreach (var b in buckets)
        {
            var h = b.HourStart.Hour;
            if (h is >= 0 and < 24)
                arr[h] = b.Kwh;
        }
        return arr;
    }

    private void WarnOnClip(IReadOnlyList<HourlyBucket> buckets, ChartOptions options)
    {
        foreach (var b in buckets)
        {
            if (b.Kwh > options.YAxisMaxKwh)
            {
                _logger?.LogWarning(
                    "Bucket at {HourStart} exceeds YAxisMaxKwh ({Max}): value={Value}. " +
                    "Bar will be clipped; consider raising CHART_Y_AXIS_MAX_KWH.",
                    b.HourStart, options.YAxisMaxKwh, b.Kwh);
            }
        }
    }

    private void WarnOnClipNegative(IReadOnlyList<HourlyBucket> buckets, ChartOptions options)
    {
        // Export buckets are plotted as -Kwh. A bucket "clips" when its plotted
        // value falls below YAxisMinKwh (a negative number).
        var minAbs = Math.Abs(options.YAxisMinKwh);
        foreach (var b in buckets)
        {
            if (b.Kwh > minAbs)
            {
                _logger?.LogWarning(
                    "Export bucket at {HourStart} exceeds |YAxisMinKwh| ({MinAbs}): value={Value}. " +
                    "Bar will be clipped; consider lowering CHART_Y_AXIS_MIN_KWH.",
                    b.HourStart, minAbs, b.Kwh);
            }
        }
    }
}
