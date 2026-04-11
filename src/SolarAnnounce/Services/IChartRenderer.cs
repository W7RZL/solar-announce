using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public interface IChartRenderer
{
    /// <summary>
    /// Renders a PNG bar chart for the given statistics result.
    /// </summary>
    /// <param name="stats">Hourly energy data.</param>
    /// <param name="options">Axis bounds and output dimensions.</param>
    /// <param name="firstHourToShow">Optional left edge of the X axis, in hours (0-23).
    /// When null, shows from hour 0.</param>
    /// <param name="lastHourToShow">Optional right edge of the X axis, in hours (0-23).
    /// When null, shows through hour 23.</param>
    byte[] RenderDailyChart(
        HaStatisticsResult stats,
        ChartOptions options,
        int? firstHourToShow = null,
        int? lastHourToShow = null);
}
