using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface IHaStatisticsClient
{
    /// <summary>
    /// Fetches today's hourly energy statistics from Home Assistant.
    /// "Today" is computed in the local timezone configured via HaClientOptions.
    /// Throws on any protocol / auth / schema failure. Callers are expected to
    /// catch and map to "unobtainable.".
    /// </summary>
    Task<HaStatisticsResult> GetTodaysHourlyStatisticsAsync(
        CancellationToken cancellationToken = default);
}
