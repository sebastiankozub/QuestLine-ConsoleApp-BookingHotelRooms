using QuickConsole.Abstractions;

namespace QuickConsole.Core;

// Help and Exit are requests like any other, so they are parsed and can be aliased. The session answers them.

internal sealed record HelpCommand : IQuery<Unit>;

internal sealed record ExitCommand : ICommand;
