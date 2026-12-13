using QuickConsole;
using QuickConsole.Abstractions;
using QuickConsole.Commands;

namespace UserInterfaceTest;

public class ConsoleCommandsTests
{
    [ConsoleCommand(Aliases = ["Repeat"])]
    private record EchoQuery(string Value) : IQuery<string>;

    private record DoneCommand : ICommand;

    private record PickyCommand(int Value) : ICommand
    {
        public int Value { get; } = Value > 0 ? Value : throw new ArgumentOutOfRangeException(nameof(Value));
    }

    // declarations that clash only by case
    [ConsoleCommand("Search")]
    private record SearchQuery : IQuery<string>;

    [ConsoleCommand("search")]
    private record LowerSearchQuery : IQuery<string>;

    [ConsoleCommand(Aliases = ["ECHO"])]
    private record ShoutCommand : ICommand;

    [ConsoleCommand(Aliases = ["go"])]
    private record StartCommand : ICommand;

    [ConsoleCommand(Aliases = ["GO"])]
    private record RunCommand : ICommand;

    // structs are requests too
    private readonly record struct WhisperQuery(string Value) : IQuery<string>;

    private record struct TickCommand : ICommand;

    private record struct PairCommand(int Left) : ICommand
    {
        public PairCommand(string text) : this(text.Length) { }
    }

    private static readonly ConsoleCommands Commands = new(
        [typeof(EchoQuery), typeof(DoneCommand), typeof(PickyCommand), typeof(WhisperQuery), typeof(TickCommand)],
        new Dictionary<string, string> { ["Echo"] = "Say" });

    [TestCase("Echo(x)")]
    [TestCase("  Echo ( x )  ")]
    [TestCase("Say(x)")]
    [TestCase("Repeat(x)")]
    [TestCase("echo(x)")]
    [TestCase("ECHO(x)")]
    [TestCase("say(x)")]
    [TestCase("REPEAT(x)")]
    public void Line_OrAlias_BecomesTheRequest(string line)
    {
        Assert.That(Commands.Parse(line).Value, Is.EqualTo(new EchoQuery("x")));
    }

    [Test]
    public void StructRequest_BecomesTheRequest()
    {
        var commands = new ConsoleCommands([typeof(WhisperQuery)]);

        Assert.That(commands.Parse("Whisper(x)").Value, Is.EqualTo(new WhisperQuery("x")));
    }

    [Test]
    public void StructWithoutConstructor_TakesNoArguments()
    {
        var commands = new ConsoleCommands([typeof(TickCommand)]);

        Assert.Multiple(() =>
        {
            Assert.That(commands.Parse("Tick()").Value, Is.EqualTo(default(TickCommand)));
            Assert.That(commands.Parse("Tick(1)").Error.Message, Does.Contain("Usage: Tick()"));
        });
    }

    [Test]
    public void StructWithTwoConstructors_FailsAtStartup()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => new ConsoleCommands([typeof(PairCommand)]));

        Assert.That(failure!.Message, Is.EqualTo("Command 'Pair': PairCommand needs exactly one public constructor."));
    }

    [Test]
    public void NamesDifferingOnlyByCase_Clash()
    {
        var clash = Assert.Throws<InvalidOperationException>(() => new ConsoleCommands([typeof(SearchQuery), typeof(LowerSearchQuery)]));

        Assert.That(clash!.Message, Is.EqualTo("Two commands are named 'search'."));
    }

    [TestCase(typeof(ShoutCommand), typeof(EchoQuery), "Alias 'ECHO' is also the name of a command.")]
    [TestCase(typeof(StartCommand), typeof(RunCommand), "Alias 'GO' is used by two commands.")]
    public void AliasesDifferingOnlyByCase_Clash(Type first, Type second, string message)
    {
        var clash = Assert.Throws<InvalidOperationException>(() => new ConsoleCommands([first, second]));

        Assert.That(clash!.Message, Is.EqualTo(message));
    }

    [Test]
    public void ConfiguredAlias_FindsTheCommandIgnoringCase()
    {
        var commands = new ConsoleCommands([typeof(EchoQuery)], new Dictionary<string, string> { ["echo"] = "Say" });

        Assert.That(commands.Parse("say(x)").Value, Is.EqualTo(new EchoQuery("x")));
    }

    [Test]
    public void AliasSameAsItsNameIgnoringCase_IsIgnored()
    {
        var commands = new ConsoleCommands([typeof(EchoQuery)], new Dictionary<string, string> { ["Echo"] = "ECHO" });

        Assert.That(commands.Parse("ECHO(x)").Value, Is.EqualTo(new EchoQuery("x")));
    }

    [TestCase("bad input")]
    [TestCase("Echo(unclosed")]
    [TestCase("")]
    [TestCase("   ")]
    public void MalformedLine_Fails(string line)
    {
        Assert.That(Commands.Parse(line).Error.Code, Is.EqualTo(ConsoleCommands.InvalidFormatCode));
    }

    [Test]
    public void UnknownCommand_FailsAndNamesTheLine()
    {
        var error = Commands.Parse("Nope()").Error;

        Assert.Multiple(() =>
        {
            Assert.That(error.Code, Is.EqualTo(ConsoleCommands.UnknownCommandCode));
            Assert.That(error.Message, Does.Contain("Nope()"));
        });
    }

    [Test]
    public void WrongArguments_FailWithUsage()
    {
        var error = Commands.Parse("Echo()").Error;

        Assert.Multiple(() =>
        {
            Assert.That(error.Code, Is.EqualTo(Error.ParseCode));
            Assert.That(error.Message, Does.Contain("Usage: Echo(value)"));
        });
    }

    [Test]
    public void ValueRejectedByTheRequest_IsAFailure_NotAnException()
    {
        Assert.That(Commands.Parse("Picky(0)").Error.Code, Is.EqualTo(Error.UnexpectedCode));
    }

    [Test]
    public void All_ListsCommandsByNameWithUsage()
    {
        Assert.That(Commands.All, Is.EqualTo(new[]
        {
            new CommandInfo("Done", "Done()"),
            new CommandInfo("Echo", "Echo(value)"),
            new CommandInfo("Picky", "Picky(value)"),
            new CommandInfo("Tick", "Tick()"),
            new CommandInfo("Whisper", "Whisper(value)"),
        }));
    }
}
