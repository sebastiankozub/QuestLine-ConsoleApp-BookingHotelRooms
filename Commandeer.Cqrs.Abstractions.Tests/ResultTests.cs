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
    public void Error_ToString_ContainsCodeAndMessage()
    {
        Assert.That(Error.NotFound("no hotel").ToString(), Is.EqualTo("[NotFound] no hotel"));
    }
}
