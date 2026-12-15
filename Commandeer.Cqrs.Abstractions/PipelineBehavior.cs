namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// Code that wraps the handling of a request, written once for every request (or every command) instead of in
/// each <see cref="IRequestHandler{TRequest, TResponse}"/>: auditing, saving after a successful command, timing.
/// The dispatcher runs the registered behaviours in ascending <see cref="Order"/> around the handler, in the
/// request's DI scope.
/// </summary>
/// <remarks>
/// Register a behaviour with <c>services.AddCommandeerBehavior&lt;TBehavior&gt;()</c>, or an open generic one with
/// <c>services.AddCommandeerBehavior(typeof(MyBehavior&lt;,&gt;))</c>, from <c>Commandeer.Cqrs</c>; behaviours are
/// never found by assembly scanning. A generic constraint such as <c>where TRequest : ICommand</c> limits a
/// behaviour to the requests that meet it. Return a failed <see cref="Result{T}"/> without calling <c>next</c>
/// to stop the request; an exception thrown here is a fault and becomes an
/// <see cref="Error.UnexpectedCode"/> failure, as a handler's does. A behaviour with an <see cref="Order"/> below
/// Commandeer's own runs outside that rule: it sees those failures, and what it throws itself reaches the caller.
/// </remarks>
/// <typeparam name="TRequest">The request type this behaviour wraps.</typeparam>
/// <typeparam name="TResponse">The value of a successful result.</typeparam>
public interface IPipelineBehavior<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    /// <summary>
    /// Where this behaviour runs among the others: a lower value runs further outside. The default, 0, runs
    /// inside Commandeer's own behaviours (exceptions at -400, logging, validation at -200 and events, all below 0),
    /// so it sees only valid requests; a value below -200 runs outside validation and sees invalid requests and
    /// their <c>Validation</c> failures. Equal values run in registration order.
    /// </summary>
    int Order => 0;

    /// <summary>
    /// Wraps the rest of the pipeline for <paramref name="request"/>. Call <paramref name="next"/> once to run
    /// the inner behaviours and the handler, and return its result or one of your own.
    /// </summary>
    /// <param name="request">The request being sent.</param>
    /// <param name="next">Runs the inner behaviours and then the handler.</param>
    /// <param name="cancellationToken">Cancelled when the caller gives up on the request.</param>
    /// <returns>The result the caller gets: usually what <paramref name="next"/> returned.</returns>
    Task<Result<TResponse>> HandleAsync(
        TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken);
}
