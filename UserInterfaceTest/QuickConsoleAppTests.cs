using Microsoft.Extensions.DependencyInjection;
using QuickConsole;
using QuickConsole.Abstractions;

namespace UserInterfaceTest;

public class QuickConsoleAppTests
{
    public record NoteCommand(string Text) : ICommand;

    private sealed class RecordingShell : IConsoleShell
    {
        public List<string> Calls { get; } = [];
        public List<object> Requests { get; } = [];
        public bool ThrowOnExecute { get; set; }

        public void ShowPrompt() { }

        public Task ExecuteAsync(string line, object request)
        {
            if (ThrowOnExecute)
                throw new InvalidOperationException("broken shell");

            Requests.Add(request);
            return Task.CompletedTask;
        }

        public void ShowError(string line, Error error) => Calls.Add($"error {error.Code}");

        public void ShowHelp(string line, IReadOnlyList<CommandInfo> commands) =>
            Calls.Add("help " + string.Join(",", commands.Select(c => c.Name)));

        public void ShowExit(string line) => Calls.Add($"exit [{line}]");
    }

    private RecordingShell _shell = null!;

    private async Task<RecordingShell> Run(string[] lines, Action<QuickConsoleApp>? configure = null)
    {
        var app = QuickConsoleApp.CreateBuilder([]);
        app.Input = new StringReader(string.Join(Environment.NewLine, lines));
        app.Services.AddSingleton(_shell);
        configure?.Invoke(app);

        await app.RunAsync<RecordingShell>(typeof(QuickConsoleAppTests).Assembly);

        return _shell;
    }

    [SetUp]
    public void SetUp() => _shell = new RecordingShell();

    [Test]
    public async Task TypedRequests_AreHandedToTheShell_UntilExit()
    {
        var shell = await Run(["Note(x)", "Exit()", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(shell.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(shell.Calls, Is.EqualTo(new[] { "exit [Exit()]" }));
        });
    }

    [Test]
    public async Task EndOfInput_Leaves()
    {
        var shell = await Run([]);

        Assert.That(shell.Calls, Is.EqualTo(new[] { "exit []" }));
    }

    [Test]
    public async Task LineThatIsNoCommand_IsShownAsError()
    {
        var shell = await Run(["Nope()"]);

        Assert.That(shell.Calls, Does.Contain($"error {ConsoleCommands.UnknownCommandCode}"));
    }

    [Test]
    public async Task ShellThatThrows_DoesNotEndTheSession()
    {
        _shell.ThrowOnExecute = true;

        var shell = await Run(["Note(x)", "Exit()"]);

        Assert.That(shell.Calls, Is.EqualTo(new[] { $"error {Error.UnexpectedCode}", "exit [Exit()]" }));
    }

    [Test]
    public async Task Help_ListsBuiltInsLast_AndTheyCanBeAliased()
    {
        var shell = await Run(["h()"], app => app.Aliases["Help"] = "h");

        Assert.That(shell.Calls[0], Does.StartWith("help ").And.Contain("Note").And.EndWith(",Help,Exit"));
    }

    [Test]
    public async Task StartupWork_RunsBeforeTheFirstLine()
    {
        var order = new List<string>();

        await Run(["Note(x)"], app => app.OnStart(_ =>
        {
            order.Add($"start, shell calls so far: {_shell.Requests.Count}");
            return Task.CompletedTask;
        }));

        Assert.That(order, Is.EqualTo(new[] { "start, shell calls so far: 0" }));
    }

    [Test]
    public void RequiredArgument_ReadsTheCommandLine()
    {
        var app = QuickConsoleApp.CreateBuilder(["--hotels", "h.json"]);

        Assert.Multiple(() =>
        {
            Assert.That(app.RequiredArgument("hotels"), Is.EqualTo("h.json"));
            var missing = Assert.Throws<ArgumentException>(() => app.RequiredArgument("bookings"));
            Assert.That(missing!.Message, Does.Contain("--bookings"));
        });
    }
}
