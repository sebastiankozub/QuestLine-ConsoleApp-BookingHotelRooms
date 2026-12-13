using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuickConsole.Core;
using QuickConsole.Commands;
using QuickConsole.Cqrs;
using QuickConsole;
using QuickConsole.Abstractions;
using QuickConsole.Options;

namespace UserInterfaceTest;

public class CommandLineProcessorTests
{
    private CommandLineProcessor _processor;
    private ServiceProvider _serviceProvider;
    private int? _exitCode;

    [SetUp]
    public void Setup()
    {
        _exitCode = null;

        _serviceProvider = new ServiceCollection()
            .AddSingleton<IDispatcher, Dispatcher>()
            .AddTransient<IRequestHandler<EchoQuery, string[]>, EchoQueryHandler>()
            .AddTransient<IRequestHandler<BoomCommand, int>, BoomCommandHandler>()
            .AddTransient<IRequestHandler<DoneCommand, Unit>, DoneCommandHandler>()
            .AddTransient<IRequestHandler<FailQuery, bool>, FailQueryHandler>()
            .AddTransient<IRequestHandler<BadFormatQuery, int>, BadFormatQueryHandler>()
            .AddTransient<IResultFormatter<BadFormatQuery, int>, ThrowingFormatter>()
            .BuildServiceProvider();

        var registry = new CommandRegistry(
            [typeof(EchoQuery), typeof(BoomCommand), typeof(DoneCommand), typeof(FailQuery), typeof(BadFormatQuery), typeof(NoHandlerQuery)],
            new Dictionary<string, string> { ["Echo"] = "Say" });

        var options = Options.Create(new UserInterfaceCommandsOptions { Help = "Help", Exit = "Exit" });

        _processor = new CommandLineProcessor(
            new LineCommandParser(),
            registry,
            options,
            code => _exitCode = code,
            _serviceProvider);
    }

    [TearDown]
    public void TearDown() => _serviceProvider.Dispose();

    [Test]
    public async Task UnknownCommand_ReturnsNotResolved()
    {
        var result = await _processor.ProcessCommandAsync("NoSuchCommand()");

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.InstanceOf<NotResolvedCommandLineProcessorResult>());
            Assert.That(result.Success, Is.False);
            Assert.That(result.ExceptionMessage, Does.Contain("NoSuchCommand()").And.Contain("not found"));
        });
    }

    [TestCase("bad input")]
    [TestCase("Echo(unclosed")]
    [TestCase("   ")]
    public async Task MalformedLine_ReturnsInvalidFormat(string line)
    {
        var result = await _processor.ProcessCommandAsync(line);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.InstanceOf<InvalidFormatCommandLineProcessorResult>());
            Assert.That(result.Success, Is.False);
            Assert.That(result.ExceptionMessage, Does.Contain("Invalid command format"));
        });
    }

    [Test]
    public async Task HandlerThrows_ReturnsFailureWithOriginalExceptionMessage()
    {
        var result = await _processor.ProcessCommandAsync("Boom(1)");

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.InstanceOf<NotResolvedCommandLineProcessorResult>());
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo(Error.Unexpected(BoomCommandHandler.ErrorMessage)));
        });
    }

    [Test]
    public async Task HandlerReturnsFailedResult_IsReportedWithItsErrorCodeAndMessage()
    {
        var result = await _processor.ProcessCommandAsync("Fail()");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo(Error.Validation(FailQueryHandler.ErrorMessage)));
            Assert.That(result.ExceptionMessage, Is.EqualTo("[Validation] " + FailQueryHandler.ErrorMessage));
        });
    }

    [TestCase("Say(x)")]
    [TestCase("Repeat(x)")]
    public async Task Alias_FromConfigurationOrAttribute_RunsTheCommand(string line)
    {
        var result = await _processor.ProcessCommandAsync(line);

        Assert.That(result.Result, Is.EqualTo("x" + Environment.NewLine));
    }

    [Test]
    public async Task StringCollection_IsPrintedOnePerLine()
    {
        var result = await _processor.ProcessCommandAsync("Echo(a)");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Result, Is.EqualTo("a" + Environment.NewLine));
        });
    }

    [Test]
    public async Task CommandWithoutValue_PrintsOk()
    {
        var result = await _processor.ProcessCommandAsync("Done()");

        Assert.That(result.Result, Is.EqualTo("OK"));
    }

    [Test]
    public async Task RegisteredSuccessMessage_IsPrintedInsteadOfOk()
    {
        using var services = new ServiceCollection()
            .AddSingleton<IDispatcher, Dispatcher>()
            .AddTransient<IRequestHandler<DoneCommand, Unit>, DoneCommandHandler>()
            .AddSuccessMessage<DoneCommand>("All done")
            .BuildServiceProvider();

        var processor = new CommandLineProcessor(new LineCommandParser(), new CommandRegistry([typeof(DoneCommand)]),
            Options.Create(new UserInterfaceCommandsOptions { Help = "Help", Exit = "Exit" }), null, services);

        var result = await processor.ProcessCommandAsync("Done()");

        Assert.That(result.Result, Is.EqualTo("All done"));
    }

    [Test]
    public async Task FormatterThrows_IsReportedAsUnexpectedFailure()
    {
        var result = await _processor.ProcessCommandAsync("BadFormat()");

        Assert.That(result.Error?.Code, Is.EqualTo(Error.UnexpectedCode));
    }

    [Test]
    public async Task MissingHandler_IsReportedAsFailure_NotAsUnknownCommand()
    {
        var result = await _processor.ProcessCommandAsync("NoHandler()");

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.InstanceOf<NotResolvedCommandLineProcessorResult>());
            Assert.That(result.Error?.Message, Does.Contain(nameof(NoHandlerQuery)));
        });
    }

    [Test]
    public async Task Help_ListsRegisteredCommands()
    {
        var result = await _processor.ProcessCommandAsync("Help()");

        Assert.That(result.Result, Does.Contain("Echo()").And.Contain("Boom()").And.Contain("Done()"));
    }

    [Test]
    public async Task EmptyLine_ReturnsExitResult()
    {
        var result = await _processor.ProcessCommandAsync("");
        result.PostProcess?.Invoke(0);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.InstanceOf<ExitCommandLineProcessorResult>());
            Assert.That(_exitCode, Is.EqualTo(0));
        });
    }

    [ConsoleCommand(Aliases = ["Repeat"])]
    public record EchoQuery(string Value) : IQuery<string[]>;
    public record BoomCommand(int Value) : ICommand<int>;
    public record DoneCommand : ICommand;
    public record FailQuery : IQuery<bool>;
    public record BadFormatQuery : IQuery<int>;
    public record NoHandlerQuery : IQuery<int>;

    public class EchoQueryHandler : IQueryHandler<EchoQuery, string[]>
    {
        public Task<Result<string[]>> HandleAsync(EchoQuery query, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success<string[]>([query.Value]));
    }

    public class BoomCommandHandler : ICommandHandler<BoomCommand, int>
    {
        public const string ErrorMessage = "Something went wrong inside the handler";

        public Task<Result<int>> HandleAsync(BoomCommand command, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException(ErrorMessage);
    }

    public class DoneCommandHandler : ICommandHandler<DoneCommand>
    {
        public Task<Result<Unit>> HandleAsync(DoneCommand command, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success(Unit.Value));
    }

    public class FailQueryHandler : IQueryHandler<FailQuery, bool>
    {
        public const string ErrorMessage = "Input rejected";

        public Task<Result<bool>> HandleAsync(FailQuery query, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Failure<bool>(Error.Validation(ErrorMessage)));
    }

    public class BadFormatQueryHandler : IQueryHandler<BadFormatQuery, int>
    {
        public Task<Result<int>> HandleAsync(BadFormatQuery query, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success(1));
    }

    public class ThrowingFormatter : IResultFormatter<BadFormatQuery, int>
    {
        public string Format(BadFormatQuery query, int response) => throw new InvalidOperationException("broken formatter");
    }
}
