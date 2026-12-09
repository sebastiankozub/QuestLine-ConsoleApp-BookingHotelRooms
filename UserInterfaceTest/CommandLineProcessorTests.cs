using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuickConsole.Core;
using QuickConsole.Handler;
using QuickConsole.OldCommandHandler;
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
            .AddKeyedTransient<IHandler, EchoQueryHandler>(nameof(EchoQueryHandler))
            .AddKeyedTransient<IHandler, ThrowingCommandHandler>(nameof(ThrowingCommandHandler))
            .AddKeyedTransient<IHandler, CustomResultHandler>(nameof(CustomResultHandler))
            .BuildServiceProvider();

        var handlerNames = new Dictionary<string, string>
        {
            ["Echo"] = nameof(EchoQueryHandler),
            ["Boom"] = nameof(ThrowingCommandHandler),
            ["Custom"] = nameof(CustomResultHandler),
        };

        var options = Options.Create(new UserInterfaceCommandsOptions
        {
            Help = "Help",
            Exit = "Exit",
            Search = "Search",
            Availability = "Availability",
        });

        _processor = new CommandLineProcessor(
            new LineCommandParser(),
            new Dictionary<string, IOldCommandHandler>(),
            handlerNames,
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
            Assert.That(result.ExceptionMessage, Is.EqualTo(ThrowingCommandHandler.ErrorMessage));
        });
    }

    [Test]
    public async Task QueryHandler_ReturnsResultLines()
    {
        var result = await _processor.ProcessCommandAsync("Echo(a, b)");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Result, Is.EqualTo("a" + Environment.NewLine + "b" + Environment.NewLine));
        });
    }

    [Test]
    public async Task HandlerWithCustomResultType_IsNotReportedAsNotFound()
    {
        var result = await _processor.ProcessCommandAsync("Custom()");

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.InstanceOf<NotResolvedCommandLineProcessorResult>());
            Assert.That(result.Success, Is.True);
            Assert.That(result.Message, Is.EqualTo(CustomResultHandler.ResultMessage));
        });
    }

    [Test]
    public async Task Help_ListsNewModelHandlers()
    {
        var result = await _processor.ProcessCommandAsync("Help()");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Result, Does.Contain("Echo()").And.Contain("Boom()").And.Contain("Custom()"));
        });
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

    public class EchoQueryHandler() : QueryHandler<string[]>("Echo")
    {
        public override IHandlerResult BuildResultFrom(string[] internalHandlerResult)
            => new QueryHandlerResult { ResultData = internalHandlerResult };

        protected override Task<Dictionary<string, IEnumerable<object>>> BuildParametersForHandleInternal(string[] parameters)
            => Task.FromResult(new Dictionary<string, IEnumerable<object>> { ["values"] = parameters });

        protected override Task<string[]> HandleInternalAsync(Dictionary<string, IEnumerable<object>> parametersDictionary)
            => Task.FromResult(parametersDictionary["values"].Cast<string>().ToArray());
    }

    public class ThrowingCommandHandler() : CommandHandler<int>("Boom")
    {
        public const string ErrorMessage = "Something went wrong inside the handler";

        public override CommandHandlerResult BuildResultFrom(int internalHandlerResult)
            => new() { ResultData = internalHandlerResult.ToString() };

        protected override Task<Dictionary<string, IEnumerable<object>>> BuildParametersForHandleInternal(string[] parameters)
            => Task.FromResult(new Dictionary<string, IEnumerable<object>>());

        protected override Task<int> HandleInternalAsync(Dictionary<string, IEnumerable<object>> parametersDictionary)
            => throw new InvalidOperationException(ErrorMessage);
    }

    public class CustomResultHandler() : QueryHandler<bool>("Custom")
    {
        public const string ResultMessage = "custom result";

        public override IHandlerResult BuildResultFrom(bool internalHandlerResult)
            => new CustomResult { Success = internalHandlerResult, Message = ResultMessage };

        protected override Task<Dictionary<string, IEnumerable<object>>> BuildParametersForHandleInternal(string[] parameters)
            => Task.FromResult(new Dictionary<string, IEnumerable<object>>());

        protected override Task<bool> HandleInternalAsync(Dictionary<string, IEnumerable<object>> parametersDictionary)
            => Task.FromResult(true);

        private class CustomResult : IHandlerResult
        {
            public bool Success { get; set; }
            public string? Message { get; set; }
            public Action? PostResultAction { get; set; }
        }
    }
}
