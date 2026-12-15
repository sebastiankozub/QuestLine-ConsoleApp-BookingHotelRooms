namespace WeatherWebTest;

/// <summary>
/// A fixed time in a fixed local offset, the same few lines as <c>WeatherSampleTest</c>'s, since sample test projects
/// do not reference each other. Registered as the app's <see cref="TimeProvider"/>, it keeps "today" from moving
/// while a test runs across local midnight.
/// </summary>
/// <param name="utcNow">The time <see cref="GetUtcNow"/> always returns.</param>
/// <param name="localOffset">The offset of <see cref="LocalTimeZone"/> from UTC.</param>
internal sealed class FakeTimeProvider(DateTimeOffset utcNow, TimeSpan localOffset) : TimeProvider
{
    /// <summary>The fixed time given at construction.</summary>
    /// <returns>The same instant on every call.</returns>
    public override DateTimeOffset GetUtcNow() => utcNow;

    /// <summary>A custom zone at the fixed offset, with no daylight saving.</summary>
    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("Test", localOffset, "Test", "Test");
}

/// <summary>The fixed clock the in-process weather web tests run on.</summary>
internal static class Clock
{
    /// <summary>2027-01-10 15:30 local, one hour ahead of UTC.</summary>
    /// <returns>A new clock at that time.</returns>
    public static FakeTimeProvider At() =>
        new(new DateTimeOffset(2027, 1, 10, 14, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(1));
}
