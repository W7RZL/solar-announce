using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public interface IChartRenderer
{
    byte[] RenderDailyChart(HaStatisticsResult stats, ChartOptions options);
}
