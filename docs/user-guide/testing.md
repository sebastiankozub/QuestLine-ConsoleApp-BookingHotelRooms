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
