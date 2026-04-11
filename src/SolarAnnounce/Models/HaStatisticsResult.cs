namespace SolarAnnounce.Models;

/// <summary>
/// Result of a single HA statistics fetch for a specific local date.
/// Each list contains one entry per hour bucket returned by HA, in
/// ascending time order. Empty lists are valid and mean "no data yet".
/// </summary>
/// <param name="LocalDate">The local date this result covers.</param>
/// <param name="SolarProduction">Per-hour solar production kWh.</param>
/// <param name="GridImport">Per-hour grid import kWh.</param>
/// <param name="GridExport">Per-hour grid export kWh.</param>
/// <param name="LowCarbonKwh">Optional total low-carbon energy consumed for the day,
/// in kWh. Non-null only when the client was configured with a CO₂ intensity sensor.
/// Computed as (solar_production − grid_export) + (grid_import − fossil_import),
/// where fossil_import comes from HA's energy/fossil_energy_consumption API.</param>
public record HaStatisticsResult(
    DateOnly LocalDate,
    IReadOnlyList<HourlyBucket> SolarProduction,
    IReadOnlyList<HourlyBucket> GridImport,
    IReadOnlyList<HourlyBucket> GridExport,
    double? LowCarbonKwh = null);

/// <summary>
/// A single hour's kWh value. HourStart is the instant at which the bucket
/// begins, including its local-time offset. Kwh is the per-bucket delta
/// (HA's "change" statistic) — not a cumulative value.
/// </summary>
public record HourlyBucket(DateTimeOffset HourStart, double Kwh);
