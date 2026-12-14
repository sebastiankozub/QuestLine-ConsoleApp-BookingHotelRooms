using Commandeer.Asp;
using Commandeer.Asp.TestHost;
using Commandeer.Cmd;
using Commandeer.Console;
using Microsoft.Extensions.Hosting;

// A generic-host app as R4's tests run it as a real process (TestHostProcessTests): -p runs a line with the host's
// container and exits with its code, through a top-level await that returns nothing (design D35).
var builder = Host.CreateApplicationBuilder(CommandeerAttach.WithoutOwnArguments(args));
builder.Services.AddCommandeer(typeof(CountQuery).Assembly).AddAttach();

var host = builder.Build();
host.MapAttach<CountQuery>();

await host.RunOrProcessAsync(args);
