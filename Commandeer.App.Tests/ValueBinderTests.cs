using Commandeer.Cqrs.Abstractions;

namespace Commandeer.App.Tests;

/// <summary>
/// <see cref="ValueBinder"/> (N2, design D50): which types text can be bound to, the conversion itself and the type
/// names used in messages. Console's command lines bind through it; P6 adds converters on top.
/// </summary>
public sealed class ValueBinderTests
{
    /// <summary>A room type for the enum cases; it has no member 7.</summary>
    public enum RoomType
    {
        /// <summary>A single room.</summary>
        Sgl,

        /// <summary>A double room.</summary>
        Dbl,
    }

    /// <summary>A plain class: not a string, an enum or parsable.</summary>
    private sealed class Plain;

    [TestCase(typeof(string), true)]
    [TestCase(typeof(int), true)]
    [TestCase(typeof(int?), true)]
    [TestCase(typeof(RoomType), true)]
    [TestCase(typeof(DateRange), true)]
    [TestCase(typeof(DateOnly), true)]
    [TestCase(typeof(decimal), true)]
    [TestCase(typeof(object), false)]
    [TestCase(typeof(List<int>), false)]
    [TestCase(typeof(Plain), false)]
    public void CanBind_accepts_strings_enums_and_parsables(Type type, bool expected) =>
        Assert.That(ValueBinder.CanBind(type), Is.EqualTo(expected));

    private static IEnumerable<TestCaseData> GoodText()
    {
        yield return new TestCaseData("42", typeof(int), 42);
        yield return new TestCaseData("5", typeof(int?), 5);
        yield return new TestCaseData("sgl", typeof(RoomType), RoomType.Sgl);
        yield return new TestCaseData("2026-12-01", typeof(DateOnly), new DateOnly(2026, 12, 1));
        yield return new TestCaseData("1.5", typeof(decimal), 1.5m);
        yield return new TestCaseData("H1", typeof(string), "H1");
    }

    [TestCaseSource(nameof(GoodText))]
    public void TryBind_converts_text(string text, Type type, object expected)
    {
        var bound = ValueBinder.TryBind(text, type, out var value);

        Assert.Multiple(() =>
        {
            Assert.That(bound, Is.True);
            Assert.That(value, Is.EqualTo(expected));
        });
    }

    [TestCase("abc", typeof(int))]
    [TestCase("7", typeof(RoomType))]
    [TestCase("2026-13-01", typeof(DateOnly))]
    public void TryBind_refuses_bad_text(string text, Type type)
    {
        var bound = ValueBinder.TryBind(text, type, out var value);

        Assert.Multiple(() =>
        {
            Assert.That(bound, Is.False);
            Assert.That(value, Is.Null);
        });
    }

    [Test]
    public void TryBind_on_an_unbindable_type_throws() =>
        Assert.That(() => ValueBinder.TryBind("x", typeof(object), out _),
            Throws.ArgumentException.With.Message.Contains("System.Object"));

    [TestCase(typeof(int), "whole number")]
    [TestCase(typeof(long), "whole number")]
    [TestCase(typeof(uint), "whole number")]
    [TestCase(typeof(int?), "whole number")]
    [TestCase(typeof(DateRange), "date or date range")]
    [TestCase(typeof(decimal), "Decimal")]
    public void TypeName_names_the_type_for_messages(Type type, string expected) =>
        Assert.That(ValueBinder.TypeName(type), Is.EqualTo(expected));
}
