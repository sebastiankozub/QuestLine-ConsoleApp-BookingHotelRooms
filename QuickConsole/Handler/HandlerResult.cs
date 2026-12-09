namespace QuickConsole.Handler;

public interface IHandlerResult
{
    bool Success { get; set; }
    string? Message { get; set; }
    Action? PostResultAction { get; set; }
}

public interface IQueryHandlerResult  : IHandlerResult
{
    string[] ResultData { get; set; }
}

public interface ICommandHandlerResult : IHandlerResult
{
    string ResultData { get; set; }
}

public class CommandHandlerResult : ICommandHandlerResult
{
    public bool Success { get; set; } = true;
    public string? Message { get; set; }
    public required string ResultData { get; set; }
    public Action? PostResultAction { get; set; }
}

public class QueryHandlerResult : IQueryHandlerResult
{
    public bool Success { get; set; } = true;
    public string? Message { get; set; }
    public required string[] ResultData { get; set; }
    public Action? PostResultAction { get; set; }
}

/// <summary>Result of a handler that failed; carries the <see cref="Abstractions.Error"/> to show to the user.</summary>
public class FailureHandlerResult(Abstractions.Error error) : IHandlerResult
{
    public bool Success { get; set; } = false;
    public string? Message { get; set; }
    public Action? PostResultAction { get; set; }
    public Abstractions.Error Error { get; } = error;
}
