namespace WeatherDesktopTest;

/// <summary>The fixed clock the desktop tests that run the weather requests use.</summary>
internal static class Clock
{
    /// <summary>2027-01-10 15:30 local, one hour ahead of UTC.</summary>
    /// <returns>A new clock at that time.</returns>
    public static FakeTimeProvider At() =>
        new(new DateTimeOffset(2027, 1, 10, 14, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(1));
}
