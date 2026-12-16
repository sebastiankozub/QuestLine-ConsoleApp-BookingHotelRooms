using Commandeer.Console.Core;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// Ctrl+C for tests (A2): <see cref="Press"/> raises <see cref="Interrupted"/> as the console's source would.
/// </summary>
internal sealed class FakeInterrupts : IInterruptSource
{
    /// <inheritdoc />
    public event EventHandler? Interrupted;

    /// <summary>How many handlers listen.</summary>
    public int Listeners => Interrupted?.GetInvocationList().Length ?? 0;

    /// <summary>One Ctrl+C.</summary>
    public void Press() => Interrupted?.Invoke(this, EventArgs.Empty);

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
