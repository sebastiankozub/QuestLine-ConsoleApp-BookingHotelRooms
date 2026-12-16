# Getting started

The goal of this page is a small console app with one query, one command and a text formatter that prints the
results.

## 1. Create the project

```powershell
dotnet new console -n OrdersConsole
cd OrdersConsole
dotnet add reference ..\Commandeer.Console\Commandeer.Console.csproj
dotnet add reference ..\Commandeer.Cmd\Commandeer.Cmd.csproj
```

`Commandeer.Console` brings `Commandeer.Cqrs.Abstractions` and `Commandeer.Cqrs` with it.

## 2. Declare a query and its handler

```csharp
using Commandeer.Cqrs.Abstractions;

// typed as: ListOrders(C42)
public record ListOrdersQuery(string CustomerId) : IQuery<IReadOnlyList<string>>;

public class ListOrdersQueryHandler(IOrderStore store) : IQueryHandler<ListOrdersQuery, IReadOnlyList<string>>
{
    public Task<Result<IReadOnlyList<string>>> HandleAsync(ListOrdersQuery query, CancellationToken ct = default)
    {
        var orders = store.ForCustomer(query.CustomerId);
        return Task.FromResult<Result<IReadOnlyList<string>>>(
            orders.Count > 0 ? Result.Success(orders) : Error.NotFound($"Customer {query.CustomerId} has no orders."));
    }
}
```

The command name is the type name without its `Query` or `Command` suffix: `ListOrders`. The arguments
are the constructor's parameters, in order.

## 3. Declare a command

```csharp
// typed as: CancelOrder(7)
public record CancelOrderCommand(int OrderId) : ICommand;

public class CancelOrderCommandHandler(IOrderStore store) : ICommandHandler<CancelOrderCommand>
{
    public Task<Result<Unit>> HandleAsync(CancelOrderCommand command, CancellationToken ct = default) =>
        Task.FromResult<Result<Unit>>(store.Cancel(command.OrderId) ? Unit.Value : Error.NotFound("No such order."));
}
```

## 4. Write the text formatter

Commandeer gives you each result as a C# object; a formatter turns it into the text the user sees. See
[Output and the prompt](output-and-prompt.md) for details.

```csharp
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

sealed class OrdersTextFormatter : IOutputFormatter
{
    public string Format(SessionOutcome outcome) => outcome.Kind switch
    {
        _ when outcome.Result.IsFailure => outcome.Result.Error.ToString(),     // "[NotFound] No such order."
        OutcomeKind.Exit => "Bye",
        OutcomeKind.Help => string.Join(Environment.NewLine,
            ((IReadOnlyList<CommandInfo>)outcome.Result.Value).Select(c => c.Usage)),
        _ => outcome.Result.Value switch
        {
            IReadOnlyList<string> orders => string.Join(Environment.NewLine, orders),
            Unit => "OK",
            var other => other.ToString() ?? "",
        },
    };
}
```

## 5. Build and run the app

```csharp
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cmd;
using Commandeer.Console;

var app = CommandeerApp.CreateBuilder(args);

app.Services.AddSingleton<IOrderStore, InMemoryOrderStore>();
app.Aliases["ListOrders"] = "lo";                              // optional: lo(C42) works too
app.AddTextOutput(Console.Out, new OrdersTextFormatter());     // what the user sees
app.Console.Prompt = "> ";

return await app.RunOrProcessAsync();                          // the prompt, or -p lines; returns the exit code
```

`RunOrProcessAsync()` (project `Commandeer.Cmd`) runs the prompt, or with `-p "line"` the given lines and
exits with a code ([Runs and scripts](runs-and-scripts.md)). An app that only ever has the prompt can call
`await app.RunAsync();` from `Commandeer.Console` instead. Both scan the app's entry assembly for requests,
handlers and validators (pass assemblies to scan others) and check that every command has exactly one handler.
Then `RunAsync`, and `RunOrProcessAsync` without `-p`, run the prompt loop, which ends when the user types
`Exit()` or input ends; a `-p` run runs its lines without a prompt and exits.

```
> ListOrders(C42)
#1001
#1002
> lo(c42)
#1001
#1002
> CancelOrder(x)
[Parse] 'x' is not a valid whole number for 'orderId'. Usage: CancelOrder(orderId)
> Help()
CancelOrder(orderId)
ListOrders(customerId)
Help()
Exit()
> Exit()
Bye
```

## Startup arguments, settings and startup work

```csharp
var arguments = app.Arguments<OrdersArgs>();      // from: OrdersConsole --orders orders.json --days 3

app.AddSettingsFile("config.json")                 // the app's own settings, found next to the app
   .AddSettingsFile($"config.{app.Environment}.json", optional: true);
app.Options<OrdersOptions>("Orders");              // handlers and services take IOptions<OrdersOptions>

app.OnStart(async services =>                      // runs before the first prompt, in the order added
    await services.GetRequiredService<IOrderStore>().LoadAsync(arguments.Orders));

// ... after the top-level statements, at the end of Program.cs:
public record OrdersArgs(string Orders, int Days = 7);   // --orders <orders> [--days <days>]
public sealed class OrdersOptions { public int PageSize { get; set; } = 20; }   // "Orders": { "PageSize": 50 }
```

`app.Arguments<T>()` reads the app's startup arguments into a record: each constructor parameter is a
`--name value` argument, named as the parameter with a lower-case first letter (`BookingsFile` is `--bookingsFile`,
no kebab-case) and matched ignoring case, its text converted like a command's arguments (`ValueBinder`, below). A
parameter with a default value is optional, and a `bool` needs a value (`--verbose true`). A key written with `:`
(`--UserInterface:Width 80`) is configuration, and `--environment` and Commandeer's own switches (`-p`, `--script`,
`--output` and the rest) are not the app's arguments; any other key the record lacks is unknown. A missing, badly
typed or unknown argument throws a `StartupException` with every problem at once and a usage line built from the
record ([What fails at startup](#what-fails-at-startup)). A builder binds its arguments once.
`app.RequiredArgument("orders")` stays as the shortcut for a single string value; it throws an `ArgumentException`
when the value is missing.

### Settings and options

`app.Configuration` holds the app's command line and its settings files. `app.AddSettingsFile(path, optional)` adds a
JSON file: a relative path is found next to the app (`AppContext.BaseDirectory`), not in the current folder, so the
app starts the same from any folder. A missing file throws a `FileNotFoundException` unless it is optional, and a file
is read once, not reloaded when it changes. The order is fixed whatever the order of the calls: settings files first,
a later file winning over an earlier one, then the command line, so `--Orders:PageSize 10` overrides `"Orders": {
"PageSize": 50 }` in any file. A source added to `app.Configuration` directly (`AddJsonFile`) goes after the command
line and wins over it. A value set in code, such as `app.Configuration["Orders:PageSize"] = "20"`, wins over the
files and the command line, also when a settings file is added after it (unless the app removed the settings files'
place, below); a source added directly after it wins over it.
An app that clears or rearranges `app.Configuration.Sources` removes the settings files' place; a file added after
that goes last, after the command line, as `AddJsonFile` would, so it wins over the command line and over values set
in code before it; it is read once and its values go in as one in-memory source, so reloading the configuration does
not read it again; a file refused there (missing or not valid JSON) changes nothing.
Commandeer itself reads only `Logging:LogLevel` from the configuration.

`app.Options<T>("Orders")` binds the section `Orders` to `T`, so a handler or service takes `IOptions<T>`; it
returns Microsoft's `OptionsBuilder<T>` for anything more. A missing section is no error: `T` keeps its defaults. A
value that can't be converted, such as `--Orders:PageSize abc` for an `int`, stops the app when it is built, with or
without a validator ([What fails at startup](#what-fails-at-startup)).
The configuration itself resolves as `IConfiguration` (unless the app registered its own).

### Rules for arguments and settings

Rules beyond types are FluentValidation validators, as for requests: an `AbstractValidator<T>` for the startup-argument
record, or for an options class bound with `app.Options<T>`. The build runs them before any `OnStart` work, and a
refused value stops the app with a `StartupException`, every message at once with the usage line
([What fails at startup](#what-fails-at-startup)):

```csharp
public sealed class OrdersArgsValidator : AbstractValidator<OrdersArgs>
{
    public OrdersArgsValidator() => RuleFor(a => a.Days).GreaterThan(0);
}

public sealed class OrdersOptionsValidator : AbstractValidator<OrdersOptions>
{
    public OrdersOptionsValidator() => RuleFor(o => o.PageSize).InclusiveBetween(1, 100);
}
```

A console app's assembly scan registers them as it registers request validators; with App alone register them in
`app.Services` ([A tool with App alone](#a-tool-with-app-alone)). Only the record bound with `Arguments<T>()` and the
classes bound with `Options<T>` are checked, each with every validator registered for it, and async rules
(`MustAsync`) and validators that take services work. The validators are resolved in a scope of their own, disposed
before any `OnStart` work, so a validator may be scoped or take a scoped service such as a `DbContext`. The options are
read when the app is built, after your own `Configure` actions, so a value set after `Options<T>` is the one checked.
No validator means no check. A validator that throws is a fault, not a refused value: its exception comes out
unchanged.

`app.Environment` is `--environment` on the command line, else the `DOTNET_ENVIRONMENT` variable, else
`Production`; an empty value counts as not set. Use it to pick a settings file, as above. It is a plain string:
compare it as the app names its files; the generic host's names (`Development`, `Production`) match the default.

### Logging

`app.Logging` is an `ILoggingBuilder` over `app.Services`. Commandeer's own entries go through it: one line per
request ("BookRoom ended with NotFound in 3 ms."), handler faults, failing event handlers and the attach audit. It
has no provider by default, so nothing is written until the app adds one:

```csharp
// package Microsoft.Extensions.Logging.Console; stderr for every level keeps a -p run's stdout the outcomes only
app.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
app.Logging.AddFilter("Commandeer.Cqrs.LoggingBehavior", LogLevel.Information);   // levels in code, if wanted
```

Levels can also come from `app.Configuration`, under `Logging:LogLevel`, read when the app is built:

```json
{ "Logging": { "LogLevel": { "Default": "Warning", "Commandeer.Cqrs.LoggingBehavior": "Information" } } }
```

`Default` is for every category, any other key for the categories it starts, and the longer key wins. Level names
ignore case and the spaces around them. Levels are names only: a number such as "2", which a generic host accepts,
stops the app at startup, so change numbers to names in a config.json copied from such an app. A filter added in code
wins over configuration at the same category. Provider sections such as `Logging:Console` are not read: set provider
options in code. `app.Services.AddLogging(...)` configures the same logging as `app.Logging`.

## A tool with App alone

A small tool that needs startup arguments, services, logging and startup work, but no text commands, can use
`Commandeer.App` without Console. `CommandeerApp` is the same builder with commands on top, so everything above
works the same way there.

```csharp
using Commandeer.App;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

var app = AppBuilder.Create(args);
var arguments = app.Arguments<ToolArgs>();          // from: OrdersTool --orders orders.json --nights 3

app.Services.AddSingleton<IOrderStore, OrderStore>();
app.OnStart(async services => await services.GetRequiredService<IOrderStore>().LoadAsync(arguments.Orders));

app.Services.AddTransient<IValidator<ToolArgs>, ToolArgsValidator>();   // no scan with App alone: register by hand

await using var services = await app.BuildAsync();  // builds the services (IConfiguration too), validates, then OnStart

public record ToolArgs(string Orders, int Nights = 1);
public sealed class ToolArgsValidator : AbstractValidator<ToolArgs>
{
    public ToolArgsValidator() => RuleFor(a => a.Nights).GreaterThan(0);
}
```

Without `RunOrProcessAsync` nothing turns a `StartupException` into exit code 64: catch it around the code above,
write its `Message` to stderr and return 64.

`ValueBinder` turns text into the types a command's parameters and `Arguments<T>()` take, and a tool can call it for
its own text: a string, an enum (by member name, ignoring
case) or a type with its own `IParsable<T>`, such as `int`, `decimal`, `DateOnly` or `DateRange`, nullable too, read
with the invariant culture. `TryBind` returns false for text that does not convert and throws for a type it cannot
bind (check with `CanBind`). `BuildAsync` builds once. It runs the validators registered in `app.Services` for the
record and the options ([Rules for arguments and settings](#rules-for-arguments-and-settings)) before the `OnStart`
work, and throws a `StartupException` when they refuse a value; when an `OnStart` action or a validator throws, the
services are disposed and the exception comes out unchanged. A bad `Logging:LogLevel` value fails it before any
`OnStart` work, as below.
Settings, options and the environment work as in [Settings and options](#settings-and-options); `BuildAsync`
registers `app.Configuration` as `IConfiguration`.
A console app starts with `RunAsync` (or `BuildSessionAsync`, or `RunOrProcessAsync`), never with `BuildAsync`: that
would build its services without the commands and use up the builder's one build.

## What fails at startup

`RunAsync` (and `BuildSessionAsync`, and a `-p` run through `RunOrProcessAsync`) throws an
`InvalidOperationException` before any `OnStart` work runs when:

- two commands share a name, or a name and an alias clash (names compare ignoring case)
- an alias in `app.Aliases` names a command that doesn't exist
- a request has more than one public constructor, or a constructor parameter can't be bound from text
- a command has no handler (the message names the interface to implement) or has two handlers
- a value under `Logging:LogLevel` in `app.Configuration` is not a log level name (`Trace` to `Critical`, or `None`);
  a number such as "2" is refused too, on purpose, and the message quotes the value without the spaces around it

Catch the exception in `Main`, print it and return a non-zero exit code, as the sample app's
`ConsoleBookingAppEntry` does.

A `StartupException` (namespace `Commandeer.App`) is for what the app's user typed: `Arguments<T>()` throws it for
missing, badly typed and unknown startup arguments, every problem at once, then the usage line built from the record
(`Problems` and `Usage` hold them). For `OrdersConsole --days abc --colour red =x` with the `OrdersArgs` above:

```
Startup arguments are not valid:
  --orders is missing.
  'abc' is not a valid whole number for --days.
  --colour is not an argument of this app.
  =x is not an argument of this app.
Usage: OrdersConsole --orders <orders> [--days <days>]
```

Missing ones come first, then badly typed ones, both in the record's order, then unknown ones in command-line order;
an item without a key, such as `=x`, is shown as written. The usage line names the entry assembly; parameters with a
default value are in brackets.

The build throws the same `StartupException`, before any `OnStart` work, when a value of an options class bound with
`Options<T>` can't be converted, or a validator refuses the record or an options class: the record's messages first,
then each options class's in the order `Options<T>` was called, prefixed with its section. A class whose values can't
be converted is not validated. An app without a record gets `Usage: <app>` alone. For
`OrdersConsole --orders orders.json --days 0 --Orders:PageSize abc` with the validators above:

```
Startup arguments are not valid:
  'Days' must be greater than '0'.
  Orders: 'abc' is not a valid whole number for PageSize.
Usage: OrdersConsole --orders <orders> [--days <days>]
```

A property of a nested class is named with its path (`Orders: 'x' is not a valid whole number for Paging:Size.`).
A value that can't be converted inside a collection or a dictionary of the class, or for a property with a non-public
setter, still comes out as Microsoft's `InvalidOperationException`.

`RunOrProcessAsync` catches a `StartupException` thrown while it starts the app (also a validator's), at the prompt
and in a `-p` run, writes the message to stderr and returns 64 (misuse) before any line runs. `Arguments<T>()` usually
runs before `RunOrProcessAsync`, while the app is configured, so catch it in `Main` too and do the same:

```csharp
catch (StartupException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 64;
}
```

A record that cannot be bound at all (abstract, not exactly one public constructor, or a parameter type that is not a
string, an enum or `IParsable<T>`) is the app's own mistake: `Arguments<T>()` throws an `InvalidOperationException`
for it, as for a request, and so does a second `Arguments<T>()` call on the same builder. An exception the record's
own constructor throws, such as an `ArgumentException` from a check in it, comes out of `Arguments<T>()` as it is.

Next: [Requests, handlers and validators](requests-and-handlers.md).
