namespace QuickConsole.Abstractions;

/// <summary>Return type for commands that produce no value.</summary>
public readonly record struct Unit
{
    public static readonly Unit Value = new();
}
