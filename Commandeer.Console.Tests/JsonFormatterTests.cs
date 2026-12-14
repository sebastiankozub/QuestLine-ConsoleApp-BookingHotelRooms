using Commandeer.Console.Core;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary><see cref="JsonFormatter"/>: one JSON object per outcome, on one line.</summary>
public class JsonFormatterTests
{
    // private, so that the app tests that scan this assembly do not see them as commands
    private sealed record FindQuery(string Name);

    private sealed record Item(int Id, string Name);

    private enum RoomType { SGL, DBL }

    private sealed record Stay(string Guest, RoomType Room, DateOnly From);

    private JsonFormatter _formatter = null!;

    [SetUp]
    public void SetUp() => _formatter = new JsonFormatter();

    private static SessionOutcome Success(string line, OutcomeKind kind, object? request, object value) =>
        new(line, kind, request, Result.Success(value));

    private static SessionOutcome Failure(string line, OutcomeKind kind, object? request, Error error) =>
        new(line, kind, request, Result.Failure<object>(error));

    [Test]
    public void RecordAndListValues_AreObjectAndArray()
    {
        var one = _formatter.Format(Success("Find(A)", OutcomeKind.Result, new FindQuery("A"), new Item(1, "A")));
        var many = _formatter.Format(Success("Find(*)", OutcomeKind.Result, new FindQuery("*"),
            new List<Item> { new(1, "A"), new(2, "B") }));

        Assert.Multiple(() =>
        {
            Assert.That(one, Is.EqualTo(
                """{"line":"Find(A)","kind":"result","request":{"name":"A"},"value":{"id":1,"name":"A"}}"""));
            Assert.That(many, Is.EqualTo(
                """{"line":"Find(*)","kind":"result","request":{"name":"*"},"value":[{"id":1,"name":"A"},{"id":2,"name":"B"}]}"""));
        });
    }

    [Test]
    public void UnitValue_IsNull()
    {
        var json = _formatter.Format(Success("Find(A)", OutcomeKind.Result, new FindQuery("A"), Unit.Value));

        Assert.That(json, Is.EqualTo("""{"line":"Find(A)","kind":"result","request":{"name":"A"},"value":null}"""));
    }

    [Test]
    public void LoneSurrogates_AreReplaced()
    {
        var json = _formatter.Format(Failure("Note(\uD800)", OutcomeKind.ParseError, null,
            Error.Validation("bad \uDC00 text", new ErrorDetail("f\uD800", "m\uDC00"))));

        // the writer replaces each lone surrogate with U+FFFD, written as its escape
        Assert.That(json, Is.EqualTo(
            """{"line":"Note(\uFFFD)","kind":"parseError","request":null,"error":{"code":"Validation","message":"bad \uFFFD text","details":[{"field":"f\uFFFD","message":"m\uFFFD"}]}}"""));
    }

    private sealed record Batch(Unit Saved, int Count);

    [Test]
    public void NestedUnit_IsNullToo()
    {
        var json = _formatter.Format(Success("Save()", OutcomeKind.Result, null, new Batch(Unit.Value, 2)));

        Assert.That(json, Is.EqualTo("""{"line":"Save()","kind":"result","request":null,"value":{"saved":null,"count":2}}"""));
    }

    [Test]
    public void Failure_HasCodeMessageAndDetails()
    {
        var withDetails = _formatter.Format(Failure("Find(A)", OutcomeKind.Result, new FindQuery("A"),
            Error.Validation("Dates are wrong.", new ErrorDetail("from", "must be before to"))));
        var without = _formatter.Format(Failure("Find(Z)", OutcomeKind.Result, new FindQuery("Z"),
            Error.NotFound("No item Z.")));

        Assert.Multiple(() =>
        {
            Assert.That(withDetails, Is.EqualTo(
                """{"line":"Find(A)","kind":"result","request":{"name":"A"},"error":{"code":"Validation","message":"Dates are wrong.","details":[{"field":"from","message":"must be before to"}]}}"""));
            Assert.That(without, Is.EqualTo(
                """{"line":"Find(Z)","kind":"result","request":{"name":"Z"},"error":{"code":"NotFound","message":"No item Z.","details":[]}}"""));
        });
    }

    [Test]
    public void ParseError_HasNoRequest()
    {
        var json = _formatter.Format(Failure("Fnd(A)", OutcomeKind.ParseError, null,
            new Error(ConsoleCommands.UnknownCommandCode, "Command 'Fnd' not found.")));

        Assert.That(json, Is.EqualTo(
            """{"line":"Fnd(A)","kind":"parseError","request":null,"error":{"code":"UnknownCommand","message":"Command 'Fnd' not found.","details":[]}}"""));
    }

    [Test]
    public void HelpAndExit()
    {
        IReadOnlyList<CommandInfo> commands = [new("Find", "Find(name)"), new("Help", "Help()")];

        var help = _formatter.Format(Success("Help()", OutcomeKind.Help, new HelpCommand(), commands));
        var exit = _formatter.Format(Success("", OutcomeKind.Exit, null, Unit.Value));

        Assert.Multiple(() =>
        {
            Assert.That(help, Is.EqualTo(
                """{"line":"Help()","kind":"help","request":{},"value":[{"name":"Find","usage":"Find(name)"},{"name":"Help","usage":"Help()"}]}"""));
            Assert.That(exit, Is.EqualTo("""{"line":"","kind":"exit","request":null,"value":null}"""));
        });
    }

    [Test]
    public void Value_IsOneReadableLine()
    {
        var json = _formatter.Format(Success("Stay(\"Café ✓\")", OutcomeKind.Result, null,
            new Stay("Café ✓\nRoom 2", RoomType.DBL, new DateOnly(2027, 1, 15))));

        Assert.That(json, Is.EqualTo(
            """{"line":"Stay(\"Café ✓\")","kind":"result","request":null,"value":{"guest":"Café ✓\nRoom 2","room":"DBL","from":"2027-01-15"}}"""));
    }
}
