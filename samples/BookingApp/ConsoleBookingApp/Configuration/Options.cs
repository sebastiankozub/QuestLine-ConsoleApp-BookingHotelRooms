namespace ConsoleBookingApp.Configuration;

/// <summary>
/// The booking console's look, from the section <c>UserInterface</c> of <c>config.json</c>: bound with
/// <c>app.Options&lt;UserInterfaceOptions&gt;</c>, so a service takes <c>IOptions&lt;UserInterfaceOptions&gt;</c>, and
/// read by <see cref="BookingConsole"/> before the services are built.
/// </summary>
public sealed class UserInterfaceOptions
{
    /// <summary>The section's key in the configuration.</summary>
    public const string SectionName = "UserInterface";

    /// <summary>The prompt shown before each line, such as <c>booking&gt; </c>; required.</summary>
    public string CommandPrompt { get; set; } = string.Empty;

    /// <summary>Command name to alias, for example "Availability": "Availa".</summary>
    public Dictionary<string, string> CommandsAliases { get; set; } = new();
}
