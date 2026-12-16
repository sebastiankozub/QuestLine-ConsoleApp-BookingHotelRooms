using Commandeer.Asp;
using Commandeer.Asp.TestHost;
using Commandeer.Cmd;
using Commandeer.Console;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// A generic-host app as R4's tests run it as a real process (TestHostProcessTests): -p runs a line with the host's
// container and exits with its code, through a top-level await that returns nothing (design D35). R11's test runs it
// under another account with COMMANDEER_TEST_OPERATORS_GROUP naming the operators group its pipe admits; unset, the
// pipe admits only the app's account.
var builder = Host.CreateApplicationBuilder(CommandeerAttach.WithoutOwnArguments(args));

// every console log entry, Commandeer's per-request line among them, goes to stderr, so -p's stdout is the JSON
// lines alone (docs/user-guide/hosting.md, "Logging in a -p run")
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddCommandeer(typeof(CountQuery).Assembly)
    .AddAttach(o => o.OperatorsGroup = Environment.GetEnvironmentVariable("COMMANDEER_TEST_OPERATORS_GROUP"));

var host = builder.Build();
host.MapAttach<CountQuery>();

await host.RunOrProcessAsync(args);
