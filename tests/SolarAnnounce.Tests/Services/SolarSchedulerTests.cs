using Xunit;
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class SolarSchedulerTests
{
    // Bellingham, WA coordinates (from original app)
    private const double Latitude = 48.7837;
    private const double Longitude = -122.4130;
    private const double SunsetOffset = -1.5;

    [Fact]
    public void GetNextSunset_ReturnsFutureTime()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        var now = DateTime.Now;

        DateTime sunset = scheduler.GetNextSunset(now);

        Assert.True(sunset > now, $"Expected sunset {sunset} to be after {now}");
    }

    [Fact]
    public void GetNextSunrise_ReturnsFutureTime()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        var now = DateTime.Now;

        DateTime sunrise = scheduler.GetNextSunrise(now);

        Assert.True(sunrise > now, $"Expected sunrise {sunrise} to be after {now}");
    }

    [Fact]
    public void GetNextSunset_WhenSunsetAlreadyPassed_ReturnsTomorrow()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        // Use 11:59 PM — sunset has definitely passed
        var lateNight = DateTime.Today.AddHours(23).AddMinutes(59);

        DateTime sunset = scheduler.GetNextSunset(lateNight);

        Assert.True(sunset.Date > lateNight.Date,
            $"Expected sunset date {sunset.Date} to be after {lateNight.Date}");
    }

    [Fact]
    public void GetNextSunrise_WhenSunriseAlreadyPassed_ReturnsTomorrow()
    {
        var scheduler = new SolarScheduler(Latitude, Longitude, SunsetOffset);
        // Use noon — sunrise has definitely passed
        var noon = DateTime.Today.AddHours(12);

        DateTime sunrise = scheduler.GetNextSunrise(noon);

        Assert.True(sunrise > noon,
            $"Expected sunrise {sunrise} to be after {noon}");
    }
}
