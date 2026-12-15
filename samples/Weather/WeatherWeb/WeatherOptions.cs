namespace WeatherWeb;

/// <summary>
/// The weather web app's own settings, bound from the <c>Weather</c> section of its configuration
/// (<c>appsettings.json</c>, environment variables such as <c>Weather__OpsRole</c>, or the command line). The
/// <c>Ops</c> authorization policy takes its role from <see cref="OpsRole"/>, so the same policy guards an endpoint
/// and <c>AddReading</c> on the attach pipe.
/// </summary>
internal sealed class WeatherOptions
{
    /// <summary>The configuration section the options are bound from.</summary>
    public const string Section = "Weather";

    /// <summary>
    /// The role a caller needs to pass the <c>Ops</c> policy: a role claim of a signed-in user, or a group of the
    /// account a <c>-r</c> caller runs as (on Windows, for example <c>BUILTIN\Users</c>). <c>ops</c> unless configured.
    /// </summary>
    public string OpsRole { get; set; } = "ops";
}
