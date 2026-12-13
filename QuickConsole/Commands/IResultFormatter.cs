namespace QuickConsole.Commands;

/// <summary>
/// Turns the response of <typeparamref name="TRequest"/> into console text.
/// Only needed when the default output is not good enough.
/// </summary>
public interface IResultFormatter<in TRequest, in TResponse>
{
    string Format(TRequest request, TResponse response);
}
