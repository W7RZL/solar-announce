namespace SolarAnnounce.Options;

/// <summary>
/// Rendering configuration for the daily bar chart. Bounds are in kWh per hour.
/// </summary>
public record ChartOptions(
    double YAxisMinKwh,
    double YAxisMaxKwh,
    int WidthPixels,
    int HeightPixels);
