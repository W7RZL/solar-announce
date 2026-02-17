using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface ITigoScraper
{
    Task<SolarReport> GetDailyReportAsync(CancellationToken cancellationToken = default);
}
