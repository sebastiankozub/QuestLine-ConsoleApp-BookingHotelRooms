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

    /// <summary>
    /// <see cref="LoggingBehavior{TRequest, TResponse}"/>: logs one line per request with its name, outcome code and
    /// duration; inside the exception behaviour, so it sees faults as exceptions.
    /// </summary>
    public const int Logging = -300;

    /// <summary>
    /// <see cref="ValidationBehavior{TRequest, TResponse}"/>: stops an invalid request before the behaviours inside
    /// it and the handler, with every validator's failures in one <see cref="Error.ValidationCode"/> failure.
    /// </summary>
    public const int Validation = -200;

    /// <summary>
    /// <see cref="EventBehavior{TRequest, TResponse}"/>: publishes the events a command raised once its result,
    /// leaving the app's behaviours, is a success; inside validation, outside every app behaviour.
    /// </summary>
    public const int Event = -100;

    /// <summary>The default order of an app's behaviour, inside every built-in.</summary>
    public const int App = 0;
}
