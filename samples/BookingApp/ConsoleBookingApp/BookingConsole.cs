using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Commandeer.Console;
using ConsoleBookingApp.Configuration;

namespace ConsoleBookingApp;

/// <summary>
/// How the booking console looks and reads: aliases, prompt, the banner and <see cref="BookingTextFormatter"/>.
/// Shared by <see cref="ConsoleBookingAppEntry"/> and the tests, so the tests see the app as it runs.
/// </summary>
internal static class BookingConsole
{
    /// <summary>
    /// Adds the aliases and prompt from <paramref name="options"/>, writes <see cref="BookingTextFormatter.Banner"/> once
    /// when the app starts at the prompt (<see cref="RunMode.Prompt"/>, not in a <c>-p</c> run), and attaches the
    /// booking text to <see cref="ConsoleHostOptions.Output"/>.
    /// </summary>
    /// <param name="app">
    /// The app being built; set <see cref="ConsoleHostOptions.Output"/> first to write elsewhere.
    /// </param>
    /// <param name="options">The user interface settings, the section <c>UserInterface</c>.</param>
    /// <exception cref="InvalidOperationException">No prompt is configured.</exception>
    public static void Configure(CommandeerApp app, IOptions<UserInterfaceOptions> options)
    {
        var ui = options.Value;
        if (string.IsNullOrEmpty(ui.CommandPrompt))
            throw new InvalidOperationException($"{UserInterfaceOptions.SectionName}:CommandPrompt is not configured.");

        foreach (var (command, alias) in ui.CommandsAliases)
            app.Aliases[command] = alias;

        var output = app.Console.Output;
        app.Console.Prompt = ui.CommandPrompt;
        app.OnStart(services => services.GetRequiredService<RunMode>() == RunMode.Prompt
            ? output.WriteAsync(BookingTextFormatter.Banner)
            : Task.CompletedTask);
        app.AddTextOutput(output, new BookingTextFormatter(options));
    }
}
