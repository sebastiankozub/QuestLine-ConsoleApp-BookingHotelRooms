# Testing

## Handlers and validators

They are plain classes. Create them with fakes and assert on the `Result`:

```csharp
[Test]
public async Task Cancelling_an_unknown_order_is_not_found()
{
    var handler = new CancelOrderCommandHandler(new InMemoryOrderStore());

    var result = await handler.HandleAsync(new CancelOrderCommand(999));

    Assert.That(result.Error.Code, Is.EqualTo(Error.NotFoundCode));
}
```

## Through the dispatcher

To check that validators and handlers work together, register them with `AddCommandeerCqrs` and send the
request. See [Using the CQRS core without a console](dispatcher-only.md).

## Parsing and binding

`ConsoleCommands` turns a line into a request without running anything, which makes it easy to check
your command names, aliases and argument types:

```csharp
var commands = new ConsoleCommands([typeof(ListOrdersQuery), typeof(CancelOrderCommand)],
                                   new Dictionary<string, string> { ["ListOrders"] = "lo" });

Assert.That(commands.Parse("lo(C42)").Value, Is.EqualTo(new ListOrdersQuery("C42")));
Assert.That(commands.Parse("CancelOrder(x)").Error.Code, Is.EqualTo(Error.ParseCode));
```

## The whole app

Set `app.Input` to a `StringReader` with the lines to type and attach your formatter to a `StringWriter`.
The app then runs the real startup, the prompt loop and your formatter, all in-process:

```csharp
var output = new StringWriter();
var app = CommandeerApp.CreateBuilder([]);
app.Input = new StringReader("ListOrders(C42)" + Environment.NewLine + "Exit()");
app.AddTextOutput(output, new OrdersTextFormatter());
app.Services.AddSingleton<IOrderStore>(new InMemoryOrderStore());

await app.RunAsync(typeof(OrdersTextFormatter).Assembly);

Assert.That(output.ToString(), Does.Contain("#1001"));
```

To check the objects rather than the text, attach your own `IOutputSink` that keeps each `SessionOutcome`
with `app.AddOutput(sink)`. Set `app.Console.Output` to a `StringWriter` too if you want to see the prompt.

The sample's `samples/BookingApp/ConsoleBookingAppTest/BookingTextFormatterTests.cs` uses this approach.

To test a `-p` run the same way, pass the switches to `CreateBuilder` and check the exit code that
`RunOrProcessAsync` (`Commandeer.Cmd`) returns:

```csharp
var app = CommandeerApp.CreateBuilder(["-p", "ListOrders(C42)"]);
app.AddTextOutput(output, new OrdersTextFormatter());
app.Services.AddSingleton<IOrderStore>(new InMemoryOrderStore());

var code = await app.RunOrProcessAsync(typeof(OrdersTextFormatter).Assembly);

Assert.That(code, Is.EqualTo(0));
```

## The session without a prompt

To run lines one by one and check each outcome, build the session instead of the prompt loop. From the
builder, `BuildSessionAsync` runs the real startup (services and `OnStart`) without a console:

```csharp
var app = CommandeerApp.CreateBuilder([]);
app.Services.AddSingleton<IOrderStore>(new InMemoryOrderStore());
await using var session = await app.BuildSessionAsync(typeof(ListOrdersQuery).Assembly);

var outcome = await session.ExecuteAsync("ListOrders(C42)");

Assert.That(outcome.Result.IsSuccess, Is.True);
```

Or from a plain `ServiceCollection`, with the registration every host uses:

```csharp
var services = new ServiceCollection().AddSingleton<IOrderStore>(new InMemoryOrderStore());
services.AddCommandeer(typeof(ListOrdersQuery).Assembly);
await using var provider = services.BuildServiceProvider();
await using var session = provider.GetRequiredService<ICommandSessionFactory>().CreateSession();

var outcome = await session.ExecuteAsync("ListOrders(C42)");
```

See [Hosting the session in your own app](embedding.md) for threads, order and disposing.
