namespace SolarAnnounce.Services;

public interface ISolarScheduler
{
    DateTime GetNextSunset(DateTime afterTime);
    DateTime GetNextSunrise(DateTime afterTime);
    Task WaitForSunsetAsync(CancellationToken cancellationToken = default);
    Task WaitForSunriseAsync(CancellationToken cancellationToken = default);
}
