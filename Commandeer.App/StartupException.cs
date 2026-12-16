namespace Commandeer.App;

/// <summary>
/// The app was started with startup arguments or settings it cannot use: every problem at once, and the usage line that
/// says how to start it (design D50). <see cref="AppBuilder.Arguments{T}"/> throws it for missing, badly typed and
/// unknown arguments, and the build (<see cref="AppBuilder.BuildAsync"/>, and Console's builds on it) for values a
/// FluentValidation validator refuses, before any <see cref="AppBuilder.OnStart"/> action (P9).
/// <c>Commandeer.Cmd</c>'s <c>RunOrProcessAsync</c> catches it, writes <see cref="Exception.Message"/> to stderr and
/// returns exit code 64.
/// </summary>
/// <remarks>
/// The message is <c>Startup arguments are not valid:</c>, then each problem on its own line indented by two spaces,
/// then the usage line, joined with <see cref="Environment.NewLine"/>. A validator's messages for an options class start
/// with its section (<c>UserInterface: ...</c>); an app without a startup-argument record gets <c>Usage: &lt;app&gt;</c>.
/// An app that binds its arguments before <c>RunOrProcessAsync</c> catches it in <c>Main</c> and does the same.
/// </remarks>
public sealed class StartupException : Exception
{
    /// <summary>The first line of every <see cref="StartupException"/>'s message.</summary>
    private const string Heading = "Startup arguments are not valid:";

    /// <summary>
    /// Creates the exception from the problems found and the usage line; the message lists them as the remarks on
    /// <see cref="StartupException"/> describe.
    /// </summary>
    /// <param name="problems">
    /// Each problem as one sentence, such as <c>--hotels is missing.</c>, in the order to show.
    /// </param>
    /// <param name="usage">The usage line, such as <c>Usage: orders --orders &lt;orders&gt;</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="problems"/> or <paramref name="usage"/> is null.</exception>
    public StartupException(IEnumerable<string> problems, string usage)
        : this(Validated(problems), usage ?? throw new ArgumentNullException(nameof(usage)))
    {
    }

    /// <summary>Creates the exception from a list already copied.</summary>
    /// <param name="problems">The problems, in order.</param>
    /// <param name="usage">The usage line.</param>
    private StartupException(IReadOnlyList<string> problems, string usage)
        : base(string.Join(Environment.NewLine, problems.Select(p => "  " + p).Prepend(Heading).Append(usage)))
    {
        Problems = problems;
        Usage = usage;
    }

    /// <summary>Each problem as one sentence, in the order the message shows them.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>
    /// The usage line, such as <c>Usage: ConsoleBookingApp --hotels &lt;hotels&gt; --bookings &lt;bookings&gt;</c>.
    /// </summary>
    public string Usage { get; }

    /// <summary>Copies <paramref name="problems"/> into a list, refusing null.</summary>
    /// <param name="problems">The problems.</param>
    /// <returns>A copy of them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="problems"/> is null.</exception>
    private static IReadOnlyList<string> Validated(IEnumerable<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        return [.. problems];
    }
}
