namespace SolarAnnounce.Models;

/// <summary>
/// Result of a single HA statistics fetch for "today in local time".
/// Each list contains one entry per hour bucket returned by HA, in
/// ascending time order. Empty lists are valid and mean "no data yet".
/// </summary>
public record HaStatisticsResult(
    DateOnly LocalDate,
    IReadOnlyList<HourlyBucket> SolarProduction,
    IReadOnlyList<HourlyBucket> GridImport,
    IReadOnlyList<HourlyBucket> GridExport);

/// <summary>
/// A single hour's kWh value. HourStart is the instant at which the bucket
/// begins, including its local-time offset. Kwh is the per-bucket delta
/// (HA's "change" statistic) — not a cumulative value.
/// </summary>
public record HourlyBucket(DateTimeOffset HourStart, double Kwh);
