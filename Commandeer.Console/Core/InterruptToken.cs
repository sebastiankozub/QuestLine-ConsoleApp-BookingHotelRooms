namespace Commandeer.Console.Core;

/// <summary>
/// A <see cref="CancellationToken"/> that the first Ctrl+C of an <see cref="IInterruptSource"/> cancels, for a host
/// whose whole run stops on Ctrl+C: a <c>-p</c> run (exit 130) and the <c>-r</c> client (design D37). Later presses
/// are held back too, so the host ends its own way.
/// </summary>
internal sealed class InterruptToken : IDisposable
{
    private readonly IInterruptSource _source;
    private readonly CancellationTokenSource _interrupted = new();

    /// <summary>Starts listening to <paramref name="source"/> until <see cref="Dispose"/>.</summary>
    /// <param name="source">Where Ctrl+C comes from; not disposed with this.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public InterruptToken(IInterruptSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _source.Interrupted += OnInterrupted;
    }

    /// <summary>Cancelled by the first Ctrl+C.</summary>
    public CancellationToken Token => _interrupted.Token;

    /// <summary>Stops listening; a press after this ends the process as usual.</summary>
    public void Dispose()
    {
        _source.Interrupted -= OnInterrupted;
        _interrupted.Dispose();
    }

    private void OnInterrupted(object? sender, EventArgs e)
    {
        try
        {
            _interrupted.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // a press that raced Dispose: the run is over already
        }
    }
}
