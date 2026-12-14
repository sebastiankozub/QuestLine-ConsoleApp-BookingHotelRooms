using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs.Abstractions.Tests;

public class ResultTests
{
    private static readonly Error SomeError = Error.Validation("bad input");

    [Test]
    public void Success_IsSuccess_HasNoError()
    {
        var result = Result.Success();

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.IsFailure, Is.False);
            Assert.That(() => result.Error, Throws.InvalidOperationException);
        });
    }

    [Test]
    public void Failure_IsFailure_ExposesError()
    {
        var result = Result.Failure(SomeError);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error, Is.EqualTo(SomeError));
        });
    }

    [Test]
    public void Failure_NullError_Throws()
    {
        Assert.That(() => Result.Failure(null!), Throws.ArgumentNullException);
    }

    [Test]
    public void GenericSuccess_ExposesValue()
    {
        var result = Result.Success(42);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value, Is.EqualTo(42));
            Assert.That(result.TryGetValue(out var value), Is.True);
            Assert.That(value, Is.EqualTo(42));
        });
    }

    [Test]
    public void GenericFailure_ValueThrows_AndTryGetValueIsFalse()
    {
        var result = Result.Failure<int>(SomeError);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsFailure, Is.True);
            Assert.That(result.Error, Is.EqualTo(SomeError));
            Assert.That(() => result.Value, Throws.InvalidOperationException);
            Assert.That(result.TryGetValue(out _), Is.False);
        });
    }

    [Test]
    public void ImplicitConversions_FromValueAndError()
    {
        Result<string> ok = "value";
        Result<string> failed = SomeError;
        Result plain = SomeError;

        Assert.Multiple(() =>
        {
            Assert.That(ok.Value, Is.EqualTo("value"));
            Assert.That(failed.Error, Is.EqualTo(SomeError));
            Assert.That(plain.IsFailure, Is.True);
        });
    }

    [Test]
    public void Map_TransformsSuccess_PassesFailureThrough()
    {
        var mapped = Result.Success(2).Map(x => x * 10);
        var failed = Result.Failure<int>(SomeError).Map(x => x * 10);

        Assert.Multiple(() =>
        {
            Assert.That(mapped.Value, Is.EqualTo(20));
            Assert.That(failed.Error, Is.EqualTo(SomeError));
        });
    }

    [Test]
    public void Bind_ChainsSteps_StopsAtFirstFailure()
    {
        var calledSecond = false;

        var result = Result.Success(1)
            .Bind(_ => Result.Failure<int>(SomeError))
            .Bind(x => { calledSecond = true; return Result.Success(x); });

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.EqualTo(SomeError));
            Assert.That(calledSecond, Is.False);
        });
    }

    [Test]
    public void Result_ComparesByValue()
    {
        var success = Result.Success();
        var sameSuccess = Result.Success();
        var failure = Result.Failure(Error.NotFound("x"));
        var sameFailure = Result.Failure(Error.NotFound("x"));
        var otherFailure = Result.Failure(Error.NotFound("y"));

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.EqualTo(sameSuccess));
            Assert.That(success == sameSuccess, Is.True);
            Assert.That(success.GetHashCode(), Is.EqualTo(sameSuccess.GetHashCode()));
            Assert.That(failure, Is.EqualTo(sameFailure));
            Assert.That(failure == sameFailure, Is.True);
            Assert.That(failure.GetHashCode(), Is.EqualTo(sameFailure.GetHashCode()));
            Assert.That(success, Is.Not.EqualTo(failure));
            Assert.That(success != failure, Is.True);
            Assert.That(failure, Is.Not.EqualTo(otherFailure));
            Assert.That(failure != otherFailure, Is.True);
        });
    }

    [Test]
    public void GenericResult_ComparesByValue()
    {
        var fortyTwo = Result.Success(42);
        var sameFortyTwo = Result.Success(42);
        var failure = Result.Failure<int>(SomeError);

        Assert.Multiple(() =>
        {
            Assert.That(fortyTwo, Is.EqualTo(sameFortyTwo));
            Assert.That(fortyTwo == sameFortyTwo, Is.True);
            Assert.That(fortyTwo.GetHashCode(), Is.EqualTo(sameFortyTwo.GetHashCode()));
            Assert.That(fortyTwo, Is.Not.EqualTo(Result.Success(43)));
            Assert.That(fortyTwo != Result.Success(43), Is.True);
            Assert.That(failure, Is.EqualTo(Result.Failure<int>(SomeError)));
            Assert.That(failure.GetHashCode(), Is.EqualTo(Result.Failure<int>(SomeError).GetHashCode()));
            Assert.That(failure.Equals((object)Result.Failure(SomeError)), Is.False);
            Assert.That(failure.Equals((object)Result.Failure<string>(SomeError)), Is.False);
            Assert.That(Result.Success(Unit.Value).Equals((object)Result.Success()), Is.False);
        });
    }
}
