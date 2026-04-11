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
public record HaClientOptions(
    string Url,
    string Token,
    string SolarSensor,
    string GridImportSensor,
    string GridExportSensor,
    string Timezone);
