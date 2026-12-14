using System.Collections.Concurrent;
using Commandeer.Console;
using Microsoft.Extensions.Logging;

namespace Commandeer.Cmd.Tests;

/// <summary>Every outcome an app's output gets, with the thread it got it on.</summary>
internal sealed class RecordingSink : IOutputSink
{
    private readonly ConcurrentQueue<(SessionOutcome Outcome, int Thread)> _written = new();

    public IReadOnlyList<SessionOutcome> Outcomes => _written.Select(w => w.Outcome).ToList();

    public IReadOnlyList<int> Threads => _written.Select(w => w.Thread).ToList();

    public IEnumerable<object> Requests => Outcomes.Where(o => o.Request is not null).Select(o => o.Request!);

    /// <summary>Called with each outcome before it is recorded, for example to look at the attach pipe meanwhile.</summary>
    public Action<SessionOutcome> OnWrite { get; set; } = _ => { };

    public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        OnWrite(outcome);
        _written.Enqueue((outcome, Environment.CurrentManagedThreadId));
        return ValueTask.CompletedTask;
    }
}

/// <summary>One event a <see cref="RecordingLoggerFactory"/> logger got, with its structured fields.</summary>
internal sealed record LogEvent(string Category, LogLevel Level, EventId Id, IReadOnlyDictionary<string, object?> Fields);

/// <summary>An app's <see cref="ILoggerFactory"/> that keeps every event of every category.</summary>
internal sealed class RecordingLoggerFactory : ILoggerFactory
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyList<LogEvent> Events => [.. _events];

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private sealed class Logger(RecordingLoggerFactory factory, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();

            factory._events.Enqueue(new LogEvent(category, logLevel, eventId, fields));
        }
    }
}

/// <summary>A UI thread stand-in: one thread that runs everything posted to its <see cref="SynchronizationContext"/>.</summary>
internal sealed class SingleThreadContext : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
    private readonly Thread _thread;

    public SingleThreadContext()
    {
        _thread = new Thread(() =>
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                callback(state);
        })
        { IsBackground = true, Name = "test UI thread" };
        _thread.Start();
    }

    public int ThreadId => _thread.ManagedThreadId;

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    /// <summary>Runs <paramref name="work"/> on the thread, as a form's event handler would.</summary>
    public Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try
            {
                done.SetResult(await work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }, null);
        return done.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}

/// <summary>The prompt's input: <see cref="ReadLine"/> blocks until the test gives it a line.</summary>
internal sealed class BlockingInput : TextReader
{
    private readonly BlockingCollection<string?> _lines = new();

    public void Give(string? line) => _lines.Add(line);

    /// <summary>The lines given and not read yet.</summary>
    public int Unread => _lines.Count;

    public override string? ReadLine() => _lines.Take();
}

/// <summary>A listener whose every <see cref="AcceptAsync"/> throws, as a pipe the system refuses to create would.</summary>
internal sealed class ThrowingListener : Commandeer.Cmd.Attach.AttachListener
{
    private readonly TaskCompletionSource _accepted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once the server asked for a client.</summary>
    public Task Accepted => _accepted.Task;

    public bool Disposed { get; private set; }

    public override Task<Stream> AcceptAsync(CancellationToken cancellationToken)
    {
        _accepted.TrySetResult();
        throw new UnauthorizedAccessException("The pipe cannot be created.");
    }

    public override ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>A service that records whether the app's services were disposed.</summary>
internal sealed class DisposalProbe : IDisposable
{
    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}

/// <summary>
/// The console's output, slow to write every prompt after the first: a remote outcome that does not wait for the
/// typed line's prompt lands before it.
/// </summary>
internal sealed class SlowPromptWriter(string prompt) : StringWriter
{
    private int _prompts;

    public override void Write(string? value)
    {
        if (value == prompt && Interlocked.Increment(ref _prompts) > 1)
            Thread.Sleep(200);
        base.Write(value);
    }

    public override Task WriteAsync(string? value)
    {
        Write(value);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Attach servers that are not apps, for the client tests. Each accepts clients on a real listener and skips the
/// client's probe for instances: it connects and leaves first, and on Windows a probe that left before the wait breaks
/// that pipe instance, which the listener reports as an <see cref="IOException"/> and replaces.
/// </summary>
internal static class AttachStub
{
    /// <summary>
    /// Accepts the first client that sends a request, keeps that request, answers with <paramref name="reply"/> or closes
    /// without one when it is null. A positive <paramref name="delay"/> waits that long before answering, for a late
    /// reply.
    /// </summary>
    public static async Task<string> ServeOnceAsync(
        Commandeer.Cmd.Attach.AttachListener listener, string? reply, TimeSpan delay = default)
    {
        var (stream, request) = await AcceptRequestAsync(listener);
        await using (stream)
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay);
            if (reply is not null)
                await WriteLineAsync(stream, reply);
        }

        return request;
    }

    /// <summary>
    /// Accepts the first client that sends a request and never answers it: it reads on until the client closes the
    /// connection.
    /// </summary>
    /// <returns>The request, once the client closed the connection (end of stream or a broken pipe).</returns>
    public static async Task<string> ServeSilentAsync(Commandeer.Cmd.Attach.AttachListener listener)
    {
        var (stream, request) = await AcceptRequestAsync(listener);
        await using (stream)
        {
            var buffer = new byte[256];
            try
            {
                while (await stream.ReadAsync(buffer) > 0)
                {
                }
            }
            catch (IOException)
            {
                // the client went away
            }
        }

        return request;
    }

    /// <summary>
    /// Accepts a client that sends a request and answers it with <paramref name="reply"/>, then closes that connection
    /// while the client waits for input (as the server's <c>IdleTimeout</c> will, R8) and completes
    /// <paramref name="closed"/>. With <paramref name="serveAgain"/> it then accepts the next client and answers its
    /// request too; otherwise it returns, and the test stops listening.
    /// </summary>
    /// <returns>The requests, in the order they came.</returns>
    public static async Task<IReadOnlyList<string>> ServeThenCloseIdleAsync(
        Commandeer.Cmd.Attach.AttachListener listener, string reply, TaskCompletionSource closed, bool serveAgain)
    {
        var requests = new List<string>();

        var (first, request) = await AcceptRequestAsync(listener);
        await using (first)
        {
            requests.Add(request);
            await WriteLineAsync(first, reply);
        }

        closed.SetResult();
        if (!serveAgain)
            return requests;

        var (second, again) = await AcceptRequestAsync(listener);
        await using (second)
        {
            requests.Add(again);
            await WriteLineAsync(second, reply);
        }

        return requests;
    }

    // the next accepted client that sends a line (a probe sends none), with that line
    private static async Task<(Stream Stream, string Request)> AcceptRequestAsync(Commandeer.Cmd.Attach.AttachListener listener)
    {
        while (true)
        {
            Stream stream;
            try
            {
                stream = await listener.AcceptAsync(CancellationToken.None);
            }
            catch (IOException)
            {
                continue;
            }

            string? request;
            using (var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false), false, leaveOpen: true))
            {
                try
                {
                    request = await reader.ReadLineAsync();
                }
                catch (IOException)
                {
                    request = null;
                }
            }

            if (request is not null)
                return (stream, request);

            await stream.DisposeAsync();
        }
    }

    private static async Task WriteLineAsync(Stream stream, string line)
    {
        await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(line + "\n"));
        await stream.FlushAsync();
    }
}

/// <summary>The user this test process runs as, read without the code under test.</summary>
internal static class CurrentUser
{
    /// <summary>On Windows <c>DOMAIN\user</c>, elsewhere the user name.</summary>
    public static string Name =>
        OperatingSystem.IsWindows() ? System.Security.Principal.WindowsIdentity.GetCurrent().Name : Environment.UserName;

    /// <summary>The uid as the kernel reports it (Linux only).</summary>
    public static uint UserId =>
        uint.Parse(File.ReadLines("/proc/self/status").First(line => line.StartsWith("Uid:", StringComparison.Ordinal))
            .Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries)[1]);

    /// <summary>The primary gid as the kernel reports it (Linux only).</summary>
    public static uint GroupId =>
        uint.Parse(File.ReadLines("/proc/self/status").First(line => line.StartsWith("Gid:", StringComparison.Ordinal))
            .Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries)[1]);

    /// <summary>
    /// A group of this process other than its primary one, as <c>id -Gn</c> and <c>id -G</c> list them (Linux only), for
    /// an operators group the process may give its files to. Fails the test with a message when there is none.
    /// </summary>
    public static (string Name, uint Id) SecondaryGroup
    {
        get
        {
            var names = Id("-Gn");
            var ids = Id("-G").Select(id => uint.Parse(id, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            for (var i = 0; i < Math.Min(names.Length, ids.Count); i++)
            {
                if (ids[i] != GroupId)
                    return (names[i], ids[i]);
            }

            throw new AssertionException(
                $"The user running the tests ({Environment.UserName}) has no secondary group, so OperatorsGroup cannot be "
                + "tested with a group other than the primary one: add the user to one, such as 'adm'.");
        }
    }

    // the words id prints with these options
    private static string[] Id(string options)
    {
        using var id = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo("id", [options]) { RedirectStandardOutput = true })!;
        var output = id.StandardOutput.ReadToEnd();
        id.WaitForExit();
        return output.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>The name of the primary group, from <c>/etc/group</c> (Linux only).</summary>
    public static string PrimaryGroupName
    {
        get
        {
            var gid = GroupId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return File.ReadLines("/etc/group").Select(line => line.Split(':')).First(parts => parts.Length > 2 && parts[2] == gid)[0];
        }
    }
}