namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// Chains requests at the call site (design 4.4): <see cref="BindAsync"/>, <see cref="MapAsync"/> and
/// <see cref="Ensure"/> continue a <c>Task&lt;Result&lt;T&gt;&gt;</c>, such as the one
/// <see cref="ICommandDispatcher"/> or <see cref="IQueryDispatcher"/> returns, and stop at the first failure.
/// </summary>
/// <remarks>
/// They are the asynchronous forms of <see cref="Result{T}.Bind{TOut}"/> and <see cref="Result{T}.Map{TOut}"/>:
/// <c>await commands.SendAsync(a).BindAsync(id =&gt; queries.QueryAsync(new B(id)))</c> runs the query only when
/// the command succeeded, and otherwise gives the command's <see cref="Error"/>. The arguments are checked when the
/// method is called, before the task is awaited.
/// </remarks>
public static class ResultTaskExtensions
{
    /// <summary>
    /// Awaits <paramref name="task"/> and, on success, runs <paramref name="next"/> with its value, such as a second
    /// request; a failure is passed through without calling it.
    /// </summary>
    /// <typeparam name="T">The type of the first step's value.</typeparam>
    /// <typeparam name="TOut">The type of the next step's value.</typeparam>
    /// <param name="task">The first step.</param>
    /// <param name="next">Called with the value, only on success.</param>
    /// <returns>The next step's result, or the first step's failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="task"/> or <paramref name="next"/> is null.</exception>
    public static Task<Result<TOut>> BindAsync<T, TOut>(this Task<Result<T>> task, Func<T, Task<Result<TOut>>> next)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(next);

        return BindCoreAsync();

        async Task<Result<TOut>> BindCoreAsync()
        {
            var result = await task;
            return result.IsSuccess ? await next(result.Value) : Result.Failure<TOut>(result.Error);
        }
    }

    /// <summary>
    /// Awaits <paramref name="task"/> and transforms the value of a success; a failure is passed through without
    /// calling <paramref name="map"/>.
    /// </summary>
    /// <typeparam name="T">The type of the first step's value.</typeparam>
    /// <typeparam name="TOut">The type of the transformed value.</typeparam>
    /// <param name="task">The first step.</param>
    /// <param name="map">Called with the value, only on success.</param>
    /// <returns>A success with the mapped value, or the first step's failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="task"/> or <paramref name="map"/> is null.</exception>
    public static Task<Result<TOut>> MapAsync<T, TOut>(this Task<Result<T>> task, Func<T, TOut> map)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(map);

        return MapCoreAsync();

        async Task<Result<TOut>> MapCoreAsync() => (await task).Map(map);
    }

    /// <summary>
    /// Awaits <paramref name="task"/> and keeps a success whose value passes <paramref name="predicate"/>; a value
    /// that does not becomes <paramref name="error"/>, and a failure is passed through without calling the check.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="task">The step to check.</param>
    /// <param name="predicate">Called with the value, only on success; true keeps it.</param>
    /// <param name="error">The failure when the check does not hold.</param>
    /// <returns>The same success, <paramref name="error"/>, or the step's failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="task"/>, <paramref name="predicate"/> or
    /// <paramref name="error"/> is null.</exception>
    public static Task<Result<T>> Ensure<T>(this Task<Result<T>> task, Func<T, bool> predicate, Error error)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(error);

        return EnsureCoreAsync();

        async Task<Result<T>> EnsureCoreAsync()
        {
            var result = await task;
            return result.IsSuccess && !predicate(result.Value) ? Result.Failure<T>(error) : result;
        }
    }
}
