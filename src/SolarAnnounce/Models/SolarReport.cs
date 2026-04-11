namespace SolarAnnounce.Models;

/// <summary>
/// Final daily report assembled by the endpoint handler and consumed by
/// EmailReporter. DailyEnergy is the plain-text value returned to HA TTS.
/// LowCarbonEnergy, if present, is surfaced as an extra line in the email
/// body but does NOT affect the HTTP response.
/// </summary>
public record SolarReport(
    string DailyEnergy,
    DateOnly ReportDate,
    byte[]? ChartPng,
    string? LowCarbonEnergy = null);
