using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs.Abstractions.Tests;

/// <summary>
/// Composition at the call site (C8, design 4.4): <see cref="ResultTaskExtensions.BindAsync"/>,
/// <see cref="ResultTaskExtensions.MapAsync"/> and <see cref="ResultTaskExtensions.Ensure"/> on a
/// <c>Task&lt;Result&lt;T&gt;&gt;</c> run the next step only after a success and pass a failure through.
/// </summary>
public sealed class ResultTaskExtensionsTests
{
    private static readonly Error Missing = Error.NotFound("x");

    private static Task<Result<int>> Five() => Task.FromResult(Result.Success(5));

    private static Task<Result<int>> Failed() => Task.FromResult(Result.Failure<int>(Missing));

    [Test]
    public async Task BindAsync_runs_the_next_step_only_after_a_success()
    {
        var calls = 0;
        Task<Result<string>> Step(int n)
        {
            calls++;
            return Task.FromResult(Result.Success($"#{n}"));
        }

        var success = await Five().BindAsync(Step);
        var failure = await Failed().BindAsync(Step);

        Assert.Multiple(() =>
        {
            Assert.That(success.Value, Is.EqualTo("#5"));
            Assert.That(failure.IsFailure, Is.True);
            Assert.That(failure.Error, Is.EqualTo(Missing));
            Assert.That(calls, Is.EqualTo(1), "the step ran for the success only");
        });
    }

    [Test]
    public async Task MapAsync_and_Ensure_pass_a_failure_through()
    {
        var calls = 0;
        var tooSmall = Error.Validation("too small");

        var mapped = await Five().MapAsync(n => { calls++; return n * 2; });
        var mappedFailure = await Failed().MapAsync(n => { calls++; return n * 2; });
        var kept = await Five().Ensure(n => { calls++; return n > 3; }, tooSmall);
        var refused = await Five().Ensure(n => { calls++; return n > 9; }, tooSmall);
        var ensuredFailure = await Failed().Ensure(n => { calls++; return n > 3; }, tooSmall);

        Assert.Multiple(() =>
        {
            Assert.That(mapped.Value, Is.EqualTo(10));
            Assert.That(mappedFailure.Error, Is.EqualTo(Missing));
            Assert.That(kept.Value, Is.EqualTo(5));
            Assert.That(refused.IsFailure, Is.True);
            Assert.That(refused.Error, Is.EqualTo(tooSmall));
            Assert.That(ensuredFailure.Error, Is.EqualTo(Missing));
            Assert.That(calls, Is.EqualTo(3), "one map and two checks, none for a failure");
        });
    }

    [Test]
    public void Null_arguments_are_refused()
    {
        Task<Result<int>> none = null!;
        var error = Error.Validation("too small");

        Assert.Multiple(() =>
        {
            Assert.That(() => none.BindAsync(n => Task.FromResult(Result.Success(n))),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("task"));
            Assert.That(() => Five().BindAsync<int, int>(null!),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("next"));
            Assert.That(() => none.MapAsync(n => n),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("task"));
            Assert.That(() => Five().MapAsync<int, int>(null!),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("map"));
            Assert.That(() => none.Ensure(n => true, error),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("task"));
            Assert.That(() => Five().Ensure(null!, error),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("predicate"));
            Assert.That(() => Five().Ensure(n => true, null!),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("error"));
        });
    }
}
