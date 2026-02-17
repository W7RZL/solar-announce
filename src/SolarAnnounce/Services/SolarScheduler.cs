using CoordinateSharp;
using Serilog;

namespace SolarAnnounce.Services;

public class SolarScheduler : ISolarScheduler
{
    private readonly double _latitude;
    private readonly double _longitude;
    private readonly double _sunsetOffset;

    public SolarScheduler(double latitude, double longitude, double sunsetOffset)
    {
        _latitude = latitude;
        _longitude = longitude;
        _sunsetOffset = sunsetOffset;
    }

    public DateTime GetNextSunset(DateTime afterTime)
    {
        // CoordinateSharp treats DateTime as UTC. Convert local afterTime to UTC
        // so calculations are based on the correct UTC date.
        var afterUtc = afterTime.Kind == DateTimeKind.Utc
            ? afterTime
            : afterTime.ToUniversalTime();

        // Try today's UTC date first
        var coord = new Coordinate(_latitude, _longitude, afterUtc);
        var sunset = coord.CelestialInfo.SunSet;

        if (sunset.HasValue)
        {
            // Adjust for offset angle — approximate minutes per degree at this latitude
            var adjusted = sunset.Value.ToLocalTime().AddMinutes(Math.Abs(_sunsetOffset) * 4);
            if (adjusted > afterTime)
                return adjusted;
        }

        // Sunset already passed, get next UTC day's
        var tomorrowUtc = afterUtc.Date.AddDays(1);
        coord = new Coordinate(_latitude, _longitude, tomorrowUtc);
        sunset = coord.CelestialInfo.SunSet;

        if (!sunset.HasValue)
            throw new InvalidOperationException($"Could not calculate sunset for {tomorrowUtc:d}");

        return sunset.Value.ToLocalTime().AddMinutes(Math.Abs(_sunsetOffset) * 4);
    }

    public DateTime GetNextSunrise(DateTime afterTime)
    {
        // CoordinateSharp treats DateTime as UTC. Convert local afterTime to UTC
        // so calculations are based on the correct UTC date.
        var afterUtc = afterTime.Kind == DateTimeKind.Utc
            ? afterTime
            : afterTime.ToUniversalTime();

        // Try today's UTC date first
        var coord = new Coordinate(_latitude, _longitude, afterUtc);
        var sunrise = coord.CelestialInfo.SunRise;

        if (sunrise.HasValue && sunrise.Value.ToLocalTime() > afterTime)
            return sunrise.Value.ToLocalTime();

        // Sunrise already passed, get next UTC day's
        var tomorrowUtc = afterUtc.Date.AddDays(1);
        coord = new Coordinate(_latitude, _longitude, tomorrowUtc);
        sunrise = coord.CelestialInfo.SunRise;

        if (!sunrise.HasValue)
            throw new InvalidOperationException($"Could not calculate sunrise for {tomorrowUtc:d}");

        return sunrise.Value.ToLocalTime();
    }

    public async Task WaitForSunsetAsync(CancellationToken cancellationToken = default)
    {
        var sunset = GetNextSunset(DateTime.Now);
        var delay = sunset - DateTime.Now;

        if (delay > TimeSpan.Zero)
        {
            Log.Information("Waiting for sunset at {SunsetTime} ({Delay} from now)", sunset, delay);
            await Task.Delay(delay, cancellationToken);
        }
    }

    public async Task WaitForSunriseAsync(CancellationToken cancellationToken = default)
    {
        var sunrise = GetNextSunrise(DateTime.Now);
        var delay = sunrise - DateTime.Now;

        if (delay > TimeSpan.Zero)
        {
            Log.Information("Waiting for sunrise at {SunriseTime} ({Delay} from now)", sunrise, delay);
            await Task.Delay(delay, cancellationToken);
        }
    }
}
