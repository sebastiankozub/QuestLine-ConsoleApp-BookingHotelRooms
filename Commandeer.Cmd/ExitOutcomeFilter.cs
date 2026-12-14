using Commandeer.Console;

namespace Commandeer.Cmd;

/// <summary>
/// Wraps the JSON written to stdout in a <c>-p</c> run, the default when the app attached no output and the one
/// <c>--output json</c> puts in place of the console text, so it leaves exit outcomes out: one line in gives one JSON
/// line out (design D29). Every other outcome goes on to the wrapped <see cref="IOutputSink"/>.
/// </summary>
/// <param name="inner">The JSON output on stdout, a <see cref="TextSink"/> with <see cref="JsonFormatter"/>.</param>
internal sealed class ExitOutcomeFilter(IOutputSink inner) : IOutputSink
{
    /// <summary>Passes <paramref name="outcome"/> on unless it is an <see cref="OutcomeKind.Exit"/>.</summary>
    /// <param name="outcome">What a line led to.</param>
    /// <param name="cancellationToken">Passed on to the wrapped sink.</param>
    /// <returns>A task that completes when the wrapped sink is done, or at once for an exit outcome.</returns>
    public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken) =>
        outcome.Kind == OutcomeKind.Exit ? ValueTask.CompletedTask : inner.WriteAsync(outcome, cancellationToken);
}
