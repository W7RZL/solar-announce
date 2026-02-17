using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface IEmailReporter
{
    Task SendDailyReportAsync(SolarReport report, CancellationToken cancellationToken = default);
}
