using System.Runtime.InteropServices;

namespace Commandeer.Console.Core;

/// <summary>
/// The default <see cref="IInterruptSource"/>: SIGINT through <see cref="PosixSignalRegistration"/>, which is also
/// Ctrl+C on Windows. It registers only while <see cref="Interrupted"/> has a handler and cancels the default termination
/// then, so a process with nobody listening (an app's startup, an embedded session) still ends on Ctrl+C as usual.
/// </summary>
internal sealed class ConsoleInterruptSource : IInterruptSource
{
    private readonly object _lock = new();
    private EventHandler? _interrupted;
    private PosixSignalRegistration? _registration;
    private bool _disposed;

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">A handler is added after <see cref="Dispose"/>.</exception>
    public event EventHandler? Interrupted
    {
        add
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _interrupted += value;
                _registration ??= PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);
            }
        }
        remove
        {
            lock (_lock)
            {
                _interrupted -= value;
                if (_interrupted is not null)
                    return;

                // nobody listens any more: Ctrl+C ends the process again
                _registration?.Dispose();
                _registration = null;
            }
        }
    }

    /// <summary>Stops listening: the registration goes and Ctrl+C ends the process again.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _interrupted = null;
            _registration?.Dispose();
            _registration = null;
        }
    }

    /// <summary>
    /// The runtime calls this on a thread of its own; the process goes on because a handler is listening.
    /// </summary>
    private void OnSignal(PosixSignalContext context)
    {
        EventHandler? handlers;
        lock (_lock)
            handlers = _interrupted;

        if (handlers is null)
            return;

        context.Cancel = true;
        handlers(this, EventArgs.Empty);
    }
}
