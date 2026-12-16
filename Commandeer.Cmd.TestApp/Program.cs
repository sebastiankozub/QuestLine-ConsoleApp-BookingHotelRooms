using Commandeer.Cmd;
using Commandeer.Console;

// A console app as A2's tests run it as a real process (InterruptProcessTests): Ctrl+C (SIGINT) cancels a -p run's
// line with exit 130, and two presses at the idle prompt exit 0 (design D37). Its commands are Sleep(ms) and Count();
// with no output attached every outcome is a JSON line on stdout, and the prompt is "> ".
var app = CommandeerApp.CreateBuilder(args);
app.Console.Prompt = "> ";

return await app.RunOrProcessAsync();
