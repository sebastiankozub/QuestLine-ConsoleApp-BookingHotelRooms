namespace WeatherDesktopTest;

/// <summary>A fixed time in a fixed local offset, so a forecast starts on a known day.</summary>
/// <param name="utcNow">The time <see cref="GetUtcNow"/> always returns.</param>
/// <param name="localOffset">The local time zone's offset from UTC.</param>
internal sealed class FakeTimeProvider(DateTimeOffset utcNow, TimeSpan localOffset) : TimeProvider
{
    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => utcNow;

    /// <inheritdoc />
    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("Test", localOffset, "Test", "Test");
}

/// <summary>The fixed clock the desktop tests that run the weather requests use.</summary>
internal static class Clock
{
    /// <summary>2027-01-10 15:30 local, one hour ahead of UTC.</summary>
    /// <returns>A new clock at that time.</returns>
    public static FakeTimeProvider At() =>
        new(new DateTimeOffset(2027, 1, 10, 14, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(1));
}
