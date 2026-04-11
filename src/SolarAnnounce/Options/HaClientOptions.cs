namespace SolarAnnounce.Options;

/// <summary>
/// Configuration for the Home Assistant statistics client.
/// </summary>
/// <param name="Url">Base HTTP URL of the HA instance (e.g. http://YOUR_HA_HOST:8123).
/// The client converts the scheme to ws/wss and appends /api/websocket.</param>
/// <param name="Token">Long-lived access token for HA.</param>
/// <param name="SolarSensor">Entity ID of the total_increasing solar production energy sensor.</param>
/// <param name="GridImportSensor">Entity ID of the total_increasing grid import energy sensor.</param>
/// <param name="GridExportSensor">Entity ID of the total_increasing grid export energy sensor.</param>
/// <param name="Timezone">IANA timezone ID for computing "today" boundaries.
/// Bound from the TZ env var during DI setup — there is no separate HA_TIMEZONE variable.</param>
/// <param name="CO2IntensitySensor">Optional entity ID of a CO₂ intensity / fossil-percentage
/// sensor from an integration like Electricity Maps. When set, the client issues a second
/// energy/fossil_energy_consumption WebSocket call to HA and populates
/// HaStatisticsResult.LowCarbonKwh. When null, the low-carbon field stays null.</param>
public record HaClientOptions(
    string Url,
    string Token,
    string SolarSensor,
    string GridImportSensor,
    string GridExportSensor,
    string Timezone,
    string? CO2IntensitySensor = null);
