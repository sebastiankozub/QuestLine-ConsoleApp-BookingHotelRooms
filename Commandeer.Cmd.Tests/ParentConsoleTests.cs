using Commandeer.Cmd.Attach;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// <see cref="ParentConsole"/>'s choice of reader and writers for the <c>-r</c> client (R2, R3, F13): a process without
/// a console window attaches to its parent's console only for what it is missing, and opens the console's input only
/// for the prompt. The choice is the pure <see cref="ParentConsole.Choose"/>, so it runs on every OS.
/// </summary>
public class ParentConsoleTests
{
    private static readonly ParentConsole.Choice Nothing = new(Attach: false, Input: false, Output: false, Error: false);

    [Test]
    public void Lines_with_output_redirected_attach_nothing()
    {
        var choice = ParentConsole.Choose(
            forPrompt: false, hasConsoleWindow: false, inputMissing: true, outputMissing: false, errorMissing: false);

        Assert.That(choice, Is.EqualTo(Nothing), "-r \"line\" and -r --script read no input: R2's behaviour");
    }

    [Test]
    public void Prompt_without_stdin_reads_the_parent_console()
    {
        var choice = ParentConsole.Choose(
            forPrompt: true, hasConsoleWindow: false, inputMissing: true, outputMissing: false, errorMissing: false);

        Assert.That(choice, Is.EqualTo(new ParentConsole.Choice(Attach: true, Input: true, Output: false, Error: false)));
    }

    [TestCase(false, false, true, false, true, false, true, false)]
    [TestCase(false, false, false, true, true, false, false, true)]
    [TestCase(false, false, true, true, true, false, true, true)]
    [TestCase(false, true, true, true, true, false, true, true)]
    [TestCase(true, false, true, false, true, false, true, false)]
    [TestCase(true, true, true, false, true, true, true, false)]
    [TestCase(true, true, true, true, true, true, true, true)]
    public void Missing_output_attaches(
        bool forPrompt, bool inputMissing, bool outputMissing, bool errorMissing,
        bool attach, bool input, bool output, bool error)
    {
        var choice = ParentConsole.Choose(forPrompt, hasConsoleWindow: false, inputMissing, outputMissing, errorMissing);

        Assert.That(choice, Is.EqualTo(new ParentConsole.Choice(attach, input, output, error)));
    }

    [TestCase(false, true, true, true, true)]
    [TestCase(true, true, true, true, true)]
    [TestCase(false, true, false, false, false)]
    [TestCase(true, true, false, false, false)]
    [TestCase(false, false, false, false, false)]
    [TestCase(true, false, false, false, false)]
    public void Console_or_all_handles_attach_nothing(
        bool forPrompt, bool hasConsoleWindow, bool inputMissing, bool outputMissing, bool errorMissing)
    {
        var choice = ParentConsole.Choose(forPrompt, hasConsoleWindow, inputMissing, outputMissing, errorMissing);

        Assert.That(choice, Is.EqualTo(Nothing));
    }
}
