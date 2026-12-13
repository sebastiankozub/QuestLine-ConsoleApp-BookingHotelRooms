using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Core;

/// <summary>
/// The <see cref="ICommandSession"/> used by <see cref="CommandeerApp"/>: parses lines with
/// <see cref="ConsoleCommands"/>, answers <see cref="HelpCommand"/> and <see cref="ExitCommand"/>, and sends the
/// rest through <see cref="IDispatcher"/>.
/// </summary>
/// <param name="commands">Parses lines into requests; must include the built-in commands.</param>
/// <param name="dispatcher">Sends every request other than Help and Exit.</param>
internal sealed class CommandSession(ConsoleCommands commands, IDispatcher dispatcher) : ICommandSession
{
    private static readonly Result<object> Done = Result.Success<object>(Unit.Value);

    /// <inheritdoc />
    public IReadOnlyList<CommandInfo> Commands { get; } =
        commands.All.OrderBy(c => c.Name is "Help" ? 1 : c.Name is "Exit" ? 2 : 0).ToList().AsReadOnly();

    /// <inheritdoc />
    public bool IsClosed { get; private set; }

    /// <inheritdoc />
    public async Task<SessionOutcome> ExecuteAsync(string line, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (IsClosed)
            throw new InvalidOperationException("The session is closed: Exit() was executed.");

        if (string.IsNullOrWhiteSpace(line))
            return new SessionOutcome(line, OutcomeKind.Blank, null, Done);

        var parsed = commands.Parse(line);

        if (parsed.IsFailure)
            return new SessionOutcome(line, OutcomeKind.ParseError, null, Result.Failure<object>(parsed.Error));

        var request = parsed.Value;

        switch (request)
        {
            case HelpCommand:
                return new SessionOutcome(line, OutcomeKind.Help, request, Done);

            case ExitCommand:
                IsClosed = true;
                return new SessionOutcome(line, OutcomeKind.Exit, request, Done);
        }

        Result<object> result;
        try
        {
            result = await dispatcher.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // The dispatcher already turns handler faults into failures; this guards the rest of the way, with
            // the same rules: the outer message, and only the caller's own cancellation passes through.
            result = Result.Failure<object>(Error.Unexpected(ex.Message));
        }

        return new SessionOutcome(line, OutcomeKind.Result, request, result);
    }
}
