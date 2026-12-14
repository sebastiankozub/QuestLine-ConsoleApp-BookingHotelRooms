using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console;

/// <summary>
/// An output that raises <see cref="Written"/> for every outcome, for an app that hosts the session itself: a form
/// subscribes and shows the C# value. Attach one with <see cref="CommandeerApp.AddEventOutput"/>.
/// </summary>
/// <remarks>
/// Like every <see cref="IOutputSink"/>, it is called on the context <see cref="ICommandSession.ExecuteAsync"/> was
/// called from, so a WinForms handler can touch its controls. Each subscriber is called on its own, with the session's
/// rule for outputs (D24): a subscriber that throws gets the outcome again as <see cref="Error.Unexpected"/> without its
/// request, a second throw is dropped, and the other subscribers and outputs get the outcome once, unchanged. Don't
/// await <see cref="ICommandSession.ExecuteAsync"/>, <see cref="ICommandSession.CloseAsync"/> or
/// <see cref="IAsyncDisposable.DisposeAsync"/> from a subscriber: the session runs one line at a time, so it would wait
/// for itself.
/// </remarks>
public sealed class EventSink : IOutputSink
{
    /// <summary>Raised once for every outcome the session passes on (not for blank lines), in the order they happen.</summary>
    public event Action<SessionOutcome>? Written;

    /// <summary>
    /// Calls each <see cref="Written"/> subscriber with <paramref name="outcome"/>, in the order they subscribed; does
    /// nothing without subscribers. Never throws: a subscriber's fault stays with that subscriber.
    /// </summary>
    /// <param name="outcome">What a line led to.</param>
    /// <param name="cancellationToken">Not used: the subscribers run synchronously.</param>
    /// <returns>A completed task.</returns>
    public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        if (Written is not { } written)
            return ValueTask.CompletedTask;

        foreach (var subscriber in written.GetInvocationList().Cast<Action<SessionOutcome>>())
        {
            try
            {
                subscriber(outcome);
            }
            catch (Exception ex)
            {
                try
                {
                    subscriber(outcome with { Request = null, Result = Result.Failure<object>(Error.Unexpected(ex.Message)) });
                }
                catch (Exception)
                {
                    // nothing else can report it
                }
            }
        }

        return ValueTask.CompletedTask;
    }
}
