using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface IHomeAssistantClient
{
    Task AnnounceSolarProductionAsync(SolarReport report, CancellationToken cancellationToken = default);
}
