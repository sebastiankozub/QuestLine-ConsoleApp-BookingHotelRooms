using System.Text.Json;
using System.Windows.Forms;
using Commandeer.Cmd;
using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;
using WeatherDesktop;

namespace WeatherDesktopTest;

/// <summary>
/// The weather desktop app driven from a terminal (slice D4, rows 1–6): the built <c>WeatherDesktop.dll</c> runs as the
/// <c>-r</c> client in a real process, and the running app is a session built in this test process from
/// <see cref="WeatherDesktopApp.Create"/>, as the form builds it, so no window ever opens. <c>--pid</c> is always given,
/// so a weather window left open on the machine is never picked.
/// </summary>
public sealed class DrivenFromTerminalTests
{
    private static readonly string Pid = Environment.ProcessId.ToString();

    private List<SessionOutcome> _seen = null!;
    private ICommandSession? _session;

    [SetUp]
    public void SetUp()
    {
        _seen = [];
        _session = null;
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_session is not null)
            await _session.DisposeAsync();
    }

    /// <summary>A misused switch ends the client with 64 before anything of the app, a form included, is built.</summary>
    [Test]
    public async Task Client_line_runs_before_any_form_exists()
    {
        using var client = ClientProcess.Start(["-r", "--continue"]);

        var code = await client.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(client.Error, Does.Contain("--continue"));
        });
    }

    /// <summary>A forecast sent from the terminal runs in the app, and its outcome is what the form draws.</summary>
    [Test]
    public async Task Remote_forecast_reaches_the_chart()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync("-r", "Forecast(Bergen, 5)", "--pid", Pid);

        var seen = Seen();
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(replies, Has.Count.EqualTo(1));
            Assert.That(Property(replies[0], "kind"), Is.EqualTo("result"));
            Assert.That(Property(replies[0], "line"), Is.EqualTo("Forecast(Bergen, 5)"));
            Assert.That(seen, Has.Count.EqualTo(1));
        });

        var model = ForecastChartModel.TryFrom(seen[0]);
        Assert.That(model, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(model!.City, Is.EqualTo("Bergen"));
            Assert.That(model.Times, Has.Count.EqualTo(5 * 24));
        });
    }

    /// <summary>A reading sent from the terminal is reachable and changes the next forecast the form draws.</summary>
    [Test]
    public async Task Remote_reading_changes_the_next_forecast()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync(
            "-r", "AddReading(Bergen, 2027-01-10T12:00, 3.5, 0.2, 80)", "-r", "Forecast(Bergen, 1)", "--pid", Pid);

        var forecast = Seen().Select(ForecastChartModel.TryFrom).OfType<ForecastChartModel>().LastOrDefault();
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(replies, Has.Count.EqualTo(2));
            Assert.That(forecast, Is.Not.Null);
        });

        var noon = forecast!.Times.ToList().IndexOf(new DateTime(2027, 1, 10, 12, 0, 0));
        Assert.That(noon, Is.GreaterThanOrEqualTo(0));
        Assert.Multiple(() =>
        {
            Assert.That(forecast.TemperatureC[noon], Is.EqualTo(3.5));
            Assert.That(forecast.RainMm[noon], Is.EqualTo(0.2));
            Assert.That(forecast.CloudCoverPercent[noon], Is.EqualTo(80));
        });
    }

    /// <summary>A failing forecast from the terminal is a failure everywhere, and the chart keeps what it shows.</summary>
    [Test]
    public async Task Remote_failure_keeps_the_chart()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync("-r", "Forecast(Atlantis, 3)", "--pid", Pid);

        var seen = Seen();
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1), error);
            Assert.That(replies, Has.Count.EqualTo(1));
            Assert.That(replies[0].RootElement.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("NotFound"));
            Assert.That(seen, Has.Count.EqualTo(1));
            Assert.That(seen[0].Result.IsFailure, Is.True);
            Assert.That(ForecastChartModel.TryFrom(seen[0]), Is.Null);
        });
    }

    /// <summary>A remote <c>Help()</c> lists every weather command: the desktop maps everything.</summary>
    [Test]
    public async Task Help_lists_every_weather_command()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync("-r", "Help()", "--pid", Pid);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(replies, Has.Count.EqualTo(1));
        });

        var names = replies[0].RootElement.GetProperty("value").EnumerateArray()
            .Select(command => command.GetProperty("name").GetString())
            .ToList();
        Assert.That(names, Is.SupersetOf(new[] { "Forecast", "Cities", "AddReading" }));
    }

    /// <summary>A remote <c>Exit()</c> ends only the client: the session stays open, so the window would stay open.</summary>
    [Test]
    public async Task Remote_exit_leaves_the_app_running()
    {
        await StartAppAsync();

        var (code, _, error) = await RunClientAsync("-r", "Exit()", "--pid", Pid);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(_session!.IsClosed, Is.False);
            Assert.That(Seen().Select(outcome => outcome.Kind), Has.No.Member(OutcomeKind.Exit));
        });
    }

    /// <summary>
    /// A line from the terminal runs on the thread the session was built on, the form's UI thread: here an STA thread
    /// with a WinForms message loop and <see cref="WindowsFormsSynchronizationContext"/> current, as in the window
    /// (slice F17, design D30).
    /// </summary>
    [Test]
    public async Task Remote_line_runs_on_the_forms_ui_thread()
    {
        await using var ui = UiThread.Start();
        var writtenOn = new List<int>();
        var session = await ui.RunAsync(async () =>
        {
            var (app, events) = WeatherDesktopApp.Create([]);
            app.Services.AddSingleton<TimeProvider>(Clock.At());
            app.EnableAttach(o => o.AppName = "WeatherDesktop");
            events.Written += _ => { lock (writtenOn) writtenOn.Add(Environment.CurrentManagedThreadId); };
            return await app.BuildSessionAsync(WeatherDesktopApp.Requests);
        });

        try
        {
            var (code, replies, error) = await RunClientAsync("-r", "Forecast(Bergen, 2)", "--pid", Pid);

            List<int> threads;
            lock (writtenOn)
                threads = [.. writtenOn];
            Assert.Multiple(() =>
            {
                Assert.That(code, Is.EqualTo(0), error);
                Assert.That(replies, Has.Count.EqualTo(1));
                Assert.That(threads, Is.EqualTo(new[] { ui.ThreadId }), "Written ran on the UI thread, not on a pool thread");
            });
        }
        finally
        {
            await ui.RunAsync(async () =>
            {
                await session.DisposeAsync();                                // on the UI thread, before the loop ends
                return true;
            });
        }
    }

    /// <summary>
    /// Builds the app as the form does, on the fixed clock, with its pipe named as the client looks for it and the event
    /// output's outcomes collected in <see cref="_seen"/>.
    /// </summary>
    private async Task StartAppAsync()
    {
        var (app, events) = WeatherDesktopApp.Create([]);
        app.Services.AddSingleton<TimeProvider>(Clock.At());                 // last registration wins
        app.EnableAttach(o => o.AppName = "WeatherDesktop");                 // in this process the entry assembly is the test host
        events.Written += outcome => { lock (_seen) _seen.Add(outcome); };

        _session = await app.BuildSessionAsync(WeatherDesktopApp.Requests);
    }

    /// <summary>Runs the client process with <paramref name="args"/> until it ends.</summary>
    private static async Task<(int Code, List<JsonDocument> Replies, string Error)> RunClientAsync(params string[] args)
    {
        using var client = ClientProcess.Start(args);
        var code = await client.WaitForExitAsync();
        return (code, Lines(client.Output), client.Error);
    }

    /// <summary>A copy of the outcomes the event output has seen so far.</summary>
    private List<SessionOutcome> Seen()
    {
        lock (_seen)
            return [.. _seen];
    }

    /// <summary>Each non-empty stdout line read as JSON; fails the test on a line that is not.</summary>
    private static List<JsonDocument> Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => JsonDocument.Parse(line))
            .ToList();

    private static string? Property(JsonDocument line, string name) => line.RootElement.GetProperty(name).GetString();

    /// <summary>
    /// A UI thread as the window has one: an STA thread with <see cref="WindowsFormsSynchronizationContext"/> current,
    /// running <see cref="Application.Run()"/>. Disposing ends its message loop and waits for the thread.
    /// </summary>
    private sealed class UiThread : IAsyncDisposable
    {
        private readonly Thread _thread;
        private readonly TaskCompletionSource<SynchronizationContext> _context =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private UiThread() => _thread = new Thread(Loop) { IsBackground = true, Name = "UI" };

        /// <summary>The UI thread's managed thread id.</summary>
        public int ThreadId => _thread.ManagedThreadId;

        /// <summary>Starts the thread and its message loop.</summary>
        /// <returns>The running UI thread.</returns>
        public static UiThread Start()
        {
            var ui = new UiThread();
            ui._thread.SetApartmentState(ApartmentState.STA);
            ui._thread.Start();
            return ui;
        }

        /// <summary>Runs <paramref name="action"/> on the UI thread, so its awaits come back there.</summary>
        /// <typeparam name="T">The result's type.</typeparam>
        /// <param name="action">The work, started on the UI thread.</param>
        /// <returns>Its result, once it has finished.</returns>
        public async Task<T> RunAsync<T>(Func<Task<T>> action)
        {
            var context = await _context.Task;
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            context.Post(async _ =>
            {
                try
                {
                    done.SetResult(await action());
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            }, null);
            return await done.Task.WaitAsync(ClientProcess.Timeout);
        }

        /// <summary>Ends the message loop (<see cref="Application.ExitThread"/>, posted to it) and waits for the thread.</summary>
        /// <returns>A task that completes once the thread has ended.</returns>
        public async ValueTask DisposeAsync()
        {
            var context = await _context.Task;
            context.Post(_ => Application.ExitThread(), null);
            await Task.Run(() => _thread.Join(ClientProcess.Timeout));
        }

        // the thread's body: the WinForms context first, then the loop until ExitThread
        private void Loop()
        {
            var context = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(context);
            _context.SetResult(context);
            Application.Run();
        }
    }
}
