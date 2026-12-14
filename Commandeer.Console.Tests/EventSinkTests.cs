using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>The event output: <c>app.AddEventOutput()</c> raises <see cref="EventSink.Written"/> for every outcome.</summary>
public class EventSinkTests
{
    private sealed class RecordingSink(List<string> log) : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            log.Add("sink " + outcome.Line);
            return ValueTask.CompletedTask;
        }
    }

    private List<string> _log = null!;
    private RecordingSink _sink = null!;
    private CommandeerApp _app = null!;

    [SetUp]
    public void SetUp()
    {
        _log = [];
        _sink = new RecordingSink(_log);
        _app = CommandeerApp.CreateBuilder([]);
        CommandeerAppTests.RegisterOrphanHandlers(_app.Services);
        _app.AddOutput(_sink);
    }

    // this assembly is the app: Note(...) is CommandeerAppTests.NoteCommand
    private Task<ICommandSession> BuildAsync() => _app.BuildSessionAsync(typeof(EventSinkTests).Assembly);

    [Test]
    public async Task Written_RaisedForEveryOutcome_InAttachOrder()
    {
        var output = _app.AddEventOutput();
        var written = new List<SessionOutcome>();
        output.Written += outcome =>
        {
            written.Add(outcome);
            _log.Add("event " + outcome.Line);
        };

        await using var session = await BuildAsync();
        await session.ExecuteAsync("Note(a)");
        await session.ExecuteAsync("Note(b)");

        Assert.Multiple(() =>
        {
            Assert.That(written, Is.EqualTo(_sink.Outcomes));
            Assert.That(_log, Is.EqualTo(new[] { "sink Note(a)", "event Note(a)", "sink Note(b)", "event Note(b)" }));
        });
    }

    [Test]
    public async Task Written_WithoutSubscriber_DoesNothing()
    {
        _app.AddEventOutput();

        await using var session = await BuildAsync();
        var outcome = await session.ExecuteAsync("Note(a)");

        Assert.That(outcome.Result.IsSuccess, Is.True);
    }

    [Test]
    public async Task ThrowingSubscriber_GetsUnexpected_OthersGoOn()
    {
        var output = _app.AddEventOutput();
        var after = new RecordingSink(_log);
        _app.AddOutput(after);
        var written = new List<SessionOutcome>();
        output.Written += outcome =>
        {
            written.Add(outcome);
            if (written.Count == 1)
                throw new InvalidOperationException("form closed");
        };

        await using var session = await BuildAsync();
        var outcome = await session.ExecuteAsync("Note(a)");

        Assert.Multiple(() =>
        {
            Assert.That(written, Has.Count.EqualTo(2));
            Assert.That(written[1].Request, Is.Null);
            Assert.That(written[1].Result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(written[1].Result.Error.Message, Is.EqualTo("form closed"));
            Assert.That(after.Outcomes, Is.EqualTo(new[] { outcome }));
            Assert.That(outcome.Request, Is.EqualTo(new CommandeerAppTests.NoteCommand("a")));
        });
    }

    [Test]
    public async Task ThrowingSubscriber_OnlyItGetsTheRetry()
    {
        var output = _app.AddEventOutput();
        var log = new List<SessionOutcome>();
        var chart = new List<SessionOutcome>();
        output.Written += log.Add;
        output.Written += outcome =>
        {
            chart.Add(outcome);
            if (chart.Count == 1)
                throw new InvalidOperationException("chart failed");
        };

        await using var session = await BuildAsync();
        var outcome = await session.ExecuteAsync("Note(a)");

        Assert.Multiple(() =>
        {
            Assert.That(log, Is.EqualTo(new[] { outcome }), "the log saw the line once, as it ran");
            Assert.That(chart, Has.Count.EqualTo(2));
            Assert.That(chart[1].Result.Error.Message, Is.EqualTo("chart failed"));
            Assert.That(_sink.Outcomes, Is.EqualTo(new[] { outcome }));
        });
    }
}
