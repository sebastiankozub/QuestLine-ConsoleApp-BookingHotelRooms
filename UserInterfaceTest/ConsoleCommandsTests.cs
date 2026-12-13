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

    private static readonly ConsoleCommands Commands = new(
        [typeof(EchoQuery), typeof(DoneCommand), typeof(PickyCommand)],
        new Dictionary<string, string> { ["Echo"] = "Say" });

    [TestCase("Echo(x)")]
    [TestCase("  Echo ( x )  ")]
    [TestCase("Say(x)")]
    [TestCase("Repeat(x)")]
    public void Line_OrAlias_BecomesTheRequest(string line)
    {
        Assert.That(Commands.Parse(line).Value, Is.EqualTo(new EchoQuery("x")));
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
        }));
    }
}
