namespace WeatherSampleTest;

/// <summary>A fixed time in a fixed local offset.</summary>
internal sealed class FakeTimeProvider(DateTimeOffset utcNow, TimeSpan localOffset) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;

    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("Test", localOffset, "Test", "Test");
}

/// <summary>The fixed clock the weather tests run on.</summary>
internal static class Clock
{
    /// <summary>2027-01-10 15:30 local, one hour ahead of UTC.</summary>
    public static FakeTimeProvider At(int day = 10) =>
        new(new DateTimeOffset(2027, 1, day, 14, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(1));

    /// <summary>The local midnight of <see cref="At"/>'s default day, where a forecast starts.</summary>
    public static readonly DateTime Midnight = new(2027, 1, 10, 0, 0, 0);
}
