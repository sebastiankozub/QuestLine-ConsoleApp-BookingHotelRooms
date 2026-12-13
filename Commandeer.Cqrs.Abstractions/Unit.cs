namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// Return type for commands that produce no value: the response type of every <see cref="ICommand"/>.
/// An <see cref="ICommandHandler{TCommand}"/> returns <see cref="Value"/> on success.
/// </summary>
public readonly record struct Unit
{
    /// <summary>The only value of <see cref="Unit"/>.</summary>
    public static readonly Unit Value = new();
}
