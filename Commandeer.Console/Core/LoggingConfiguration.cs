using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commandeer.Console.Core;

/// <summary>
/// Reads the levels under <c>Logging:LogLevel</c> in <see cref="CommandeerApp.Configuration"/> into
/// <see cref="LoggerFilterOptions"/> for <see cref="CommandeerApp.Logging"/> (A5, design D37), with .NET's rules:
/// <c>Default</c> is the rule without a category, every other key a category prefix, and the longer category wins.
/// </summary>
/// <remarks>
/// The section is read when the options are built, so configuration added after <see cref="CommandeerApp.Logging"/>
/// was first touched still counts. <see cref="CommandeerApp"/> registers this before any filter of the app's own, so
/// a filter in code wins over configuration at the same category. Provider sections such as
/// <c>Logging:Console</c> are not read.
/// </remarks>
/// <param name="configuration">The app's configuration.</param>
internal sealed class LoggingConfiguration(IConfiguration configuration) : IConfigureOptions<LoggerFilterOptions>
{
    /// <summary>The configuration section that holds the levels.</summary>
    internal const string Section = "Logging:LogLevel";

    private const string DefaultKey = "Default";

    private static readonly string[] LevelNames = Enum.GetNames<LogLevel>();

    /// <summary>Adds one filter rule per key under <see cref="Section"/>, in the configuration's order.</summary>
    /// <param name="options">The options being built.</param>
    /// <exception cref="InvalidOperationException">A value is not the name of a <see cref="LogLevel"/>.</exception>
    public void Configure(LoggerFilterOptions options)
    {
        foreach (var setting in configuration.GetSection(Section).GetChildren())
        {
            if (setting.Value is null)
                continue;

            var category = string.Equals(setting.Key, DefaultKey, StringComparison.OrdinalIgnoreCase) ? null : setting.Key;
            options.Rules.Add(new LoggerFilterRule(null, category, Parse(setting), null));
        }
    }

    /// <summary>
    /// Reads one level by name, ignoring case and the spaces around it. Numbers such as "2" are refused on purpose,
    /// although .NET's own configuration accepts them (owner's decision, design D45); the message quotes the trimmed
    /// value, the text that was compared.
    /// </summary>
    /// <param name="setting">The setting under <see cref="Section"/>.</param>
    /// <returns>The level it names.</returns>
    /// <exception cref="InvalidOperationException">The value is not the name of a <see cref="LogLevel"/>.</exception>
    private static LogLevel Parse(IConfigurationSection setting)
    {
        var value = setting.Value!.Trim();
        if (LevelNames.FirstOrDefault(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase)) is { } name)
            return Enum.Parse<LogLevel>(name);

        throw new InvalidOperationException(
            $"{setting.Path} is '{value}', which is not a log level ({string.Join(", ", LevelNames)}).");
    }
}
