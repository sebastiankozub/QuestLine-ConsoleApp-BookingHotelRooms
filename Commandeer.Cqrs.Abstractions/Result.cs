namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// Outcome of an operation that returns no value: a success, or a failure carrying an <see cref="Error"/>.
/// </summary>
/// <remarks>
/// Expected failures travel as results instead of exceptions, from <see cref="IValidator{TRequest}"/> and
/// <see cref="IRequestHandler{TRequest, TResponse}"/> back through <see cref="IDispatcher"/>. The only subclass
/// is <see cref="Result{T}"/>, for operations that return a value.
/// </remarks>
public class Result
{
    private readonly Error? _error;

    // private protected: Result<T> is the only subclass, so success and failure keep their meaning
    private protected Result(Error? error) => _error = error;

    /// <summary>True when the operation succeeded; <see cref="Error"/> then throws.</summary>
    public bool IsSuccess => _error is null;

    /// <summary>True when the operation failed; <see cref="Error"/> says why.</summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>The failure description. Throws when the result is a success; check <see cref="IsFailure"/> first.</summary>
    /// <exception cref="InvalidOperationException">The result is a success.</exception>
    public Error Error => _error
        ?? throw new InvalidOperationException("A successful result has no error.");

    /// <summary>Creates a success without a value, as returned by a passing <see cref="IValidator{TRequest}"/>.</summary>
    /// <returns>A successful <see cref="Result"/>.</returns>
    public static Result Success() => new(null);

    /// <summary>Creates a failure. An <see cref="Abstractions.Error"/> also converts to a failure implicitly.</summary>
    /// <param name="error">Why the operation failed; not null.</param>
    /// <returns>A failed <see cref="Result"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is null.</exception>
    public static Result Failure(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));

    /// <summary>Creates a success carrying <paramref name="value"/>. A value also converts implicitly.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value of the operation.</param>
    /// <returns>A successful <see cref="Result{T}"/>.</returns>
    public static Result<T> Success<T>(T value) => new(value, null);

    /// <summary>
    /// Creates a failure of a value-returning operation, for example to pass on the <see cref="Error"/> of an
    /// earlier step as a different <see cref="Result{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type the operation would have returned.</typeparam>
    /// <param name="error">Why the operation failed; not null.</param>
    /// <returns>A failed <see cref="Result{T}"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is null.</exception>
    public static Result<T> Failure<T>(Error error) => new(default, error ?? throw new ArgumentNullException(nameof(error)));

    /// <summary>Lets <c>return Error.Validation("...")</c> stand for <see cref="Failure(Abstractions.Error)"/>.</summary>
    /// <param name="error">Why the operation failed.</param>
    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>
/// Outcome of an operation that returns a <typeparamref name="T"/> on success. Compose steps with
/// <see cref="Map{TOut}"/> and <see cref="Bind{TOut}"/>; read the value with <see cref="Value"/> or
/// <see cref="TryGetValue"/>.
/// </summary>
/// <typeparam name="T">The type of the value on success.</typeparam>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    /// <summary>
    /// Internal so results are made only through <see cref="Result.Success{T}"/>, <see cref="Result.Failure{T}"/>
    /// and the implicit conversions, which guarantee exactly one of value and error.
    /// </summary>
    /// <param name="value">The value of a success; ignored for a failure.</param>
    /// <param name="error">Null for a success; the reason for a failure.</param>
    internal Result(T? value, Error? error) : base(error) => _value = value;

    /// <summary>The returned value. Throws when the result is a failure; check <see cref="Result.IsSuccess"/> first.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure.</exception>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"A failed result has no value. {Error}");

    /// <summary>Reads the value without throwing.</summary>
    /// <param name="value">The value on success; <c>default</c> on failure.</param>
    /// <returns><see langword="true"/> when the result is a success.</returns>
    public bool TryGetValue(out T value)
    {
        value = IsSuccess ? _value! : default!;
        return IsSuccess;
    }

    /// <summary>Transforms the value of a success; a failure is passed through unchanged.</summary>
    /// <typeparam name="TOut">The type of the transformed value.</typeparam>
    /// <param name="map">Called with the value, only on success.</param>
    /// <returns>A success with the mapped value, or this failure's <see cref="Error"/>.</returns>
    public Result<TOut> Map<TOut>(Func<T, TOut> map) =>
        IsSuccess ? Success(map(_value!)) : Failure<TOut>(Error);

    /// <summary>
    /// Chains a step that can itself fail; unlike <see cref="Map{TOut}"/>, <paramref name="next"/> returns a
    /// <see cref="Result{T}"/>. A failure is passed through without calling it.
    /// </summary>
    /// <typeparam name="TOut">The type of the next step's value.</typeparam>
    /// <param name="next">Called with the value, only on success.</param>
    /// <returns>The next step's result, or this failure's <see cref="Error"/>.</returns>
    public Result<TOut> Bind<TOut>(Func<T, Result<TOut>> next) =>
        IsSuccess ? next(_value!) : Failure<TOut>(Error);

    /// <summary>Lets a handler <c>return value;</c> for a success.</summary>
    /// <param name="value">The value of the operation.</param>
    public static implicit operator Result<T>(T value) => Success(value);

    /// <summary>Lets a handler <c>return Error.NotFound("...");</c> for a failure.</summary>
    /// <param name="error">Why the operation failed.</param>
    public static implicit operator Result<T>(Error error) => Failure<T>(error);
}
