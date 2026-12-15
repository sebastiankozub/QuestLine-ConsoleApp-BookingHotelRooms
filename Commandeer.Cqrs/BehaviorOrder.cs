using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The <see cref="IPipelineBehavior{TRequest, TResponse}.Order"/> values of Commandeer's own behaviours (design
/// D37). They sit below <see cref="App"/>, so an app behaviour with the default order runs inside them.
/// </summary>
internal static class BehaviorOrder
{
    /// <summary>
    /// <see cref="ExceptionBehavior{TRequest, TResponse}"/>: turns faults into <see cref="Error.UnexpectedCode"/>
    /// failures and the caller's cancellation into <see cref="Error.CancelledCode"/> ones; the outermost built-in.
    /// </summary>
    public const int Exception = -400;

    /// <summary>Logs each request and its outcome (C5).</summary>
    public const int Logging = -300;

    /// <summary>Stops an invalid request before the behaviours inside it and the handler (C4).</summary>
    public const int Validation = -200;

    /// <summary>Publishes the events a successful command raised (C6).</summary>
    public const int Event = -100;

    /// <summary>The default order of an app's behaviour, inside every built-in.</summary>
    public const int App = 0;
}
