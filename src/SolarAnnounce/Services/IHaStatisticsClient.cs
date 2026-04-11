using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public interface IHaStatisticsClient
{
    /// <summary>
    /// Fetches hourly energy statistics from Home Assistant for a specific
    /// local date. When <paramref name="date"/> is null (the default), fetches
    /// today's data through the current instant. When <paramref name="date"/>
    /// is in the past, fetches the full midnight-to-midnight window for that
    /// day. "Local" is defined by the timezone configured via HaClientOptions.
    ///
    /// Throws on any protocol / auth / schema failure. Callers are expected to
    /// catch and map to "unobtainable.".
    /// </summary>
    Task<HaStatisticsResult> GetHourlyStatisticsAsync(
        DateOnly? date = null,
        CancellationToken cancellationToken = default);
}
