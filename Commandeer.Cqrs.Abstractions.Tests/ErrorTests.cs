using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs.Abstractions.Tests;

public class ErrorTests
{
    private static IEnumerable<TestCaseData> NewFactories()
    {
        yield return new TestCaseData((Func<string, Error>)(m => Error.Conflict(m)), "Conflict", Error.ConflictCode).SetName("Conflict");
        yield return new TestCaseData((Func<string, Error>)(m => Error.Forbidden(m)), "Forbidden", Error.ForbiddenCode).SetName("Forbidden");
        yield return new TestCaseData((Func<string, Error>)(m => Error.Cancelled(m)), "Cancelled", Error.CancelledCode).SetName("Cancelled");
    }

    [TestCaseSource(nameof(NewFactories))]
    public void NewFactories_SetTheirCode(Func<string, Error> create, string code, string constant)
    {
        var error = create("Room is booked.");

        Assert.Multiple(() =>
        {
            Assert.That(error.Code, Is.EqualTo(code));
            Assert.That(constant, Is.EqualTo(code));
            Assert.That(error.Message, Is.EqualTo("Room is booked."));
            Assert.That(error.Details, Is.Empty);
        });
    }

    [Test]
    public void WithoutDetails_DetailsIsEmpty()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Error.NotFound("Hotel not found.").Details, Is.Not.Null.And.Empty);
            Assert.That(new Error("Mine", "x").Details, Is.Not.Null.And.Empty);
        });
    }

    [Test]
    public void Factory_WithDetails_KeepsThemInOrder()
    {
        var error = Error.Validation("Dates are wrong.",
            new ErrorDetail("from", "must be before to"),
            new ErrorDetail("to", "must be in the future"));

        Assert.That(error.Details, Is.EqualTo(new[]
        {
            new ErrorDetail("from", "must be before to"),
            new ErrorDetail("to", "must be in the future"),
        }));
    }

    [Test]
    public void Constructor_CopiesTheDetails()
    {
        var list = new List<ErrorDetail> { new("from", "must be before to") };

        var error = new Error("Validation", "x", list);
        list.Add(new ErrorDetail("to", "must be in the future"));

        Assert.Multiple(() =>
        {
            Assert.That(error.Details, Has.Count.EqualTo(1));
            Assert.That(new Error("Validation", "x", null).Details, Is.Not.Null.And.Empty);
        });
    }

    private static Error FromTo(params ErrorDetail[] details) => new("Validation", "Dates are wrong.", details.ToList());

    private static readonly ErrorDetail From = new("from", "must be before to");
    private static readonly ErrorDetail To = new("to", "must be in the future");

    [Test]
    public void SameDetails_AreEqual()
    {
        var first = FromTo(From, To);
        var second = FromTo(new ErrorDetail("from", "must be before to"), new ErrorDetail("to", "must be in the future"));

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(second));
            Assert.That(first == second, Is.True);
            Assert.That(first.GetHashCode(), Is.EqualTo(second.GetHashCode()));
        });
    }

    private static IEnumerable<TestCaseData> Different()
    {
        yield return new TestCaseData(FromTo(new ErrorDetail("start", "must be before to"), To)).SetName("Field");
        yield return new TestCaseData(FromTo(From, new ErrorDetail("to", "must be later"))).SetName("Message");
        yield return new TestCaseData(FromTo(To, From)).SetName("Order");
        yield return new TestCaseData(FromTo(From)).SetName("OneFewer");
    }

    [TestCaseSource(nameof(Different))]
    public void DifferentDetails_AreNotEqual(Error other)
    {
        var error = FromTo(From, To);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Not.EqualTo(other));
            Assert.That(error != other, Is.True);
        });
    }

    [Test]
    public void NoDetails_EqualsEmptyDetails()
    {
        var plain = Error.NotFound("x");
        var empty = new Error("NotFound", "x", new List<ErrorDetail>());

        Assert.Multiple(() =>
        {
            Assert.That(plain, Is.EqualTo(empty));
            Assert.That(plain.GetHashCode(), Is.EqualTo(empty.GetHashCode()));
        });
    }

    [Test]
    public void ToString_WithoutDetails_IsCodeAndMessage()
    {
        Assert.That(Error.NotFound("Hotel not found.").ToString(), Is.EqualTo("[NotFound] Hotel not found."));
    }

    [Test]
    public void ToString_ListsEachDetailOnItsOwnLine()
    {
        var error = Error.Validation("Bad stay.",
            new ErrorDetail("from", "must be before to"),
            new ErrorDetail("", "stay is too long"));

        Assert.That(error.ToString(), Is.EqualTo(string.Join(Environment.NewLine,
            "[Validation] Bad stay.",
            "  from: must be before to",
            "  stay is too long")));
    }
}
