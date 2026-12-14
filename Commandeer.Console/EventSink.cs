namespace Commandeer.Console;

/// <summary>
/// An output that raises <see cref="Written"/> for every outcome, for an app that hosts the session itself: a form
/// subscribes and shows the C# value. Attach one with <see cref="CommandeerApp.AddEventOutput"/>.
/// </summary>
/// <remarks>
/// Like every <see cref="IOutputSink"/>, it is called on the context <see cref="ICommandSession.ExecuteAsync"/> was
/// called from, so a WinForms handler can touch its controls. A subscriber that throws gets the outcome again as
/// <see cref="Cqrs.Abstractions.Error.Unexpected"/> without its request, and the subscribers after it miss that call;
/// the other outputs go on. Don't await <see cref="ICommandSession.ExecuteAsync"/> from a subscriber: the session
/// runs one line at a time, so it would wait for itself.
/// </remarks>
public sealed class EventSink : IOutputSink
{
    /// <summary>Raised once for every outcome the session passes on (not for blank lines), in the order they happen.</summary>
    public event Action<SessionOutcome>? Written;

    /// <summary>Raises <see cref="Written"/> with <paramref name="outcome"/>; does nothing without subscribers.</summary>
    /// <param name="outcome">What a line led to.</param>
    /// <param name="cancellationToken">Not used: the subscribers run synchronously.</param>
    /// <returns>A completed task.</returns>
    public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        Written?.Invoke(outcome);
        return ValueTask.CompletedTask;
    }
}
