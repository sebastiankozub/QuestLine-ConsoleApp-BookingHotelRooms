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

Set `app.Input` to a `StringReader` with the lines to type, and write the shell so it takes a `TextWriter`
in its constructor instead of using `Console` directly. The app then runs the real startup, the prompt loop and the shell, all in-process:

```csharp
var output = new StringWriter();
var app = CommandeerApp.CreateBuilder([]);
app.Input = new StringReader("ListOrders(C42)" + Environment.NewLine + "Exit()");
app.Services.AddSingleton<TextWriter>(output);
app.Services.AddSingleton<IOrderStore>(new InMemoryOrderStore());

await app.RunAsync<OrdersShell>();

Assert.That(output.ToString(), Does.Contain("#1001"));
```

The sample's `samples/BookingApp/ConsoleBookingAppTest/BookingShellTests.cs` uses this approach.
