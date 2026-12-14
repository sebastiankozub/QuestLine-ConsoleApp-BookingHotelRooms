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
