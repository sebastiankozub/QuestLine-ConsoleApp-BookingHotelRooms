using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Core;

// Help and Exit are requests like any other, so they are parsed and can be aliased. The session answers them.

/// <summary>
/// <c>Help()</c>: answered by <see cref="CommandSession"/> with <see cref="OutcomeKind.Help"/>, never dispatched.
/// </summary>
internal sealed record HelpCommand : IQuery<Unit>;

/// <summary>
/// <c>Exit()</c>: answered by <see cref="CommandSession"/> with <see cref="OutcomeKind.Exit"/>, which closes the
/// session; never dispatched.
/// </summary>
internal sealed record ExitCommand : ICommand;
