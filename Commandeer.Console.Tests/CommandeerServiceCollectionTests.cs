using Microsoft.Extensions.DependencyInjection;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>Embedding without the builder: <c>AddCommandeer</c> in a plain container and a session from its factory.</summary>
public class CommandeerServiceCollectionTests
{
    // public: AddCommandeer scans this assembly, so it is a command here and in CommandeerAppTests (it has a handler)
    public record EchoQuery(string Text) : IQuery<string>;

    private sealed class EchoQueryHandler : IQueryHandler<EchoQuery, string>
    {
        public Task<Result<string>> HandleAsync(EchoQuery request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success("echo " + request.Text));
    }

    private sealed class RecordingSink : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            return ValueTask.CompletedTask;
        }
    }

    private ServiceCollection _services = null!;
    private RecordingSink _sink = null!;

    [SetUp]
    public void SetUp()
    {
        _services = new ServiceCollection();
        _sink = new RecordingSink();
    }

    [Test]
    public async Task SessionFromPlainServiceCollection_RunsTheLine()
    {
        CommandeerAppTests.RegisterOrphanHandlers(_services);
        _services.AddCommandeer(typeof(CommandeerServiceCollectionTests).Assembly);
        await using var provider = _services.BuildServiceProvider();

        await using var session = provider.GetRequiredService<ICommandSessionFactory>().CreateSession(_sink);
        var outcome = await session.ExecuteAsync("Echo(hi)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Result.Value, Is.EqualTo("echo hi"));
            Assert.That(_sink.Outcomes, Is.EqualTo(new[] { outcome }));
        });
    }

    [Test]
    public void AddCommandeer_CommandWithoutHandler_Throws()
    {
        CommandeerAppTests.RegisterOrphanHandlers(_services, withoutHandler: typeof(CommandeerAppTests.OrphanCommand));

        var failure = Assert.Throws<InvalidOperationException>(
            () => _services.AddCommandeer(typeof(CommandeerServiceCollectionTests).Assembly));

        Assert.That(failure!.Message,
            Is.EqualTo("Command 'Orphan' has no handler: add a class implementing ICommandHandler<OrphanCommand>."));
    }

    [Test]
    public async Task DisposingASession_LeavesTheProvider()
    {
        CommandeerAppTests.RegisterOrphanHandlers(_services);
        _services.AddCommandeer(typeof(CommandeerServiceCollectionTests).Assembly);
        await using var provider = _services.BuildServiceProvider();
        var factory = provider.GetRequiredService<ICommandSessionFactory>();

        var session = factory.CreateSession(_sink);
        await session.DisposeAsync();

        // the provider still serves: a second session runs a line through the same dispatcher
        await using var second = factory.CreateSession();
        var outcome = await second.ExecuteAsync("Echo(again)");

        Assert.Multiple(() =>
        {
            Assert.That(session.IsClosed, Is.True);
            Assert.That(_sink.Outcomes, Is.Empty, "no exit outcome on dispose");
            Assert.That(outcome.Result.Value, Is.EqualTo("echo again"));
        });
    }

    [Test]
    public void AddCommandeer_Twice_Throws_NamingTheCause()
    {
        CommandeerAppTests.RegisterOrphanHandlers(_services);
        _services.AddCommandeer(typeof(CommandeerServiceCollectionTests).Assembly);

        var failure = Assert.Throws<InvalidOperationException>(
            () => _services.AddCommandeer(typeof(CommandeerServiceCollectionTests).Assembly));

        Assert.That(failure!.Message, Does.Contain("AddCommandeer was already called"));
    }
}
