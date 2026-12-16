using Commandeer.Cmd;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Commandeer.Console.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commandeer.Asp;

/// <summary>
/// Maps what the attach pipe of a generic-host or ASP.NET app may reach, and runs the app from the command line
/// (design 6.11, 6.13, D35): <c>-p</c> runs lines with the host's container and configuration without starting the
/// host, otherwise the host runs. Extensions on <see cref="IHost"/>, so they read the same on a
/// <c>WebApplication</c>.
/// </summary>
/// <example>
/// <code>
/// var host = builder.Build();
/// host.MapAttach&lt;PendingOrdersQuery&gt;();
/// await host.RunOrProcessAsync(args);
/// </code>
/// </example>
public static class CommandeerHostExtensions
{
    /// <summary>
    /// Makes the request <typeparamref name="T"/> reachable through the attach pipe; anything not mapped is refused like
    /// an unknown command. Checked when the host starts and when <see cref="RunOrProcessAsync(IHost, string[])"/> runs:
    /// a type that is not one of the app's commands stops it. A caller reaches it only when it passes every check of
    /// every mapping that covers it.
    /// </summary>
    /// <typeparam name="T">One of the app's request types.</typeparam>
    /// <param name="host">The built host, not yet started.</param>
    /// <returns>The mapping, to add checks with <see cref="AttachRequestBuilder.Require"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's services have no <c>AddAttach()</c>, or the call comes after
    /// <see cref="RunOrProcessAsync(IHost, string[])"/> or the host's start began checking the mappings: nothing is
    /// mapped.
    /// </exception>
    public static AttachRequestBuilder MapAttach<T>(this IHost host)
    {
        var setup = SetupOf(host);
        var declaration = $"MapAttach<{CSharpName.Of(typeof(T))}>()";
        var builder = new AttachRequestBuilder { Services = host.Services, Declaration = declaration, Setup = setup };
        setup.AddBeforeSeal("MapAttach", declaration, () => setup.Mapped.Add((typeof(T), builder)));
        return builder;
    }

    /// <summary>
    /// Makes every query of the app (each <c>IQuery&lt;TResponse&gt;</c>) reachable through the attach pipe.
    /// </summary>
    /// <param name="host">The built host, not yet started.</param>
    /// <returns>The mapping, to add checks with <see cref="AttachRequestBuilder.Require"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's services have no <c>AddAttach()</c>, or the call comes after
    /// <see cref="RunOrProcessAsync(IHost, string[])"/> or the host's start began checking the mappings: nothing is
    /// mapped.
    /// </exception>
    public static AttachRequestBuilder MapAttachQueries(this IHost host)
    {
        var setup = SetupOf(host);
        var builder = new AttachRequestBuilder { Services = host.Services, Declaration = "MapAttachQueries()", Setup = setup };
        setup.AddBeforeSeal("MapAttach", builder.Declaration, () => setup.Queries.Add(builder));
        return builder;
    }

    /// <summary>
    /// Makes every request of the app reachable through the attach pipe, commands included: for local tools where that
    /// is the point. Explicit, never the default.
    /// </summary>
    /// <param name="host">The built host, not yet started.</param>
    /// <returns>The mapping, to add checks with <see cref="AttachRequestBuilder.Require"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's services have no <c>AddAttach()</c>, or the call comes after
    /// <see cref="RunOrProcessAsync(IHost, string[])"/> or the host's start began checking the mappings: nothing is
    /// mapped.
    /// </exception>
    public static AttachRequestBuilder MapAttachAll(this IHost host)
    {
        var setup = SetupOf(host);
        var builder = new AttachRequestBuilder { Services = host.Services, Declaration = "MapAttachAll()", Setup = setup };
        setup.AddBeforeSeal("MapAttach", builder.Declaration, () => setup.All.Add(builder));
        return builder;
    }

    /// <summary>
    /// Runs the lines given with <c>-p</c> (<c>--process</c>), repeated and in order, or <c>-p --script file</c>, with the
    /// host's container and configuration and without starting the host: no hosted service starts, no server listens,
    /// <c>ApplicationStarted</c> never fires. Without <c>-p</c>, runs the host (<c>RunAsync</c>) until it stops and
    /// returns 0. Lines follow the rules of a console app's <c>-p</c> (design 6.3, D27, D29): they stop at the first
    /// failure unless <c>--continue</c> is given, and the code is the first failure's. Each outcome goes to the
    /// <see cref="IOutputSink"/> services of the container, the exit outcome included; with none registered, each
    /// outcome is one JSON line on stdout and the exit outcome is left out; <c>--output json</c> puts that JSON line in
    /// place of the text outputs on stdout. Code before this call, such as a cache warm-up, runs for <c>-p</c> too.
    /// </summary>
    /// <param name="host">The built host, not yet started; it stays the app's (not disposed after a <c>-p</c> run).</param>
    /// <param name="args">
    /// The process's command-line arguments, as <c>Main</c> got them, Commandeer's switches included.
    /// </param>
    /// <returns>
    /// The exit code, also set as <see cref="Environment.ExitCode"/> for a <c>-p</c> run and for misuse, so a top-level
    /// <c>await host.RunOrProcessAsync(args);</c> exits with it: 0, 1 for a failed result, 2 for a parse error, 70 for
    /// an unexpected one, 130 when Ctrl+C stopped the run (its line is cancelled and no further line runs, even with
    /// <c>--continue</c>), or 64 when Commandeer's switches are misused (a message on stderr, nothing run). Without
    /// <c>-p</c>, 0 once the host has stopped; <see cref="Environment.ExitCode"/> is left to the app and the host.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> or <paramref name="args"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host's services have no <c>AddCommandeer</c>, a mapped type is not one of the app's commands, or a mapping
    /// requires an authorization policy the app did not register
    /// (<see cref="AttachAuthorizationExtensions.RequireAuthorization"/>), before any line runs or the host starts.
    /// </exception>
    /// <exception cref="IOException">
    /// Without <c>-p</c>: the attach pipe could not listen once the host had started (it exists already, or on Linux its
    /// socket path is too long), so the host stopped; thrown once it has stopped. Any other exception that kept the pipe
    /// from listening (for example an <see cref="UnauthorizedAccessException"/>) is rethrown the same way.
    /// </exception>
    public static Task<int> RunOrProcessAsync(this IHost host, string[] args) =>
        RunOrProcessAsync(host, args, System.Console.Out, System.Console.Error);

    /// <summary>
    /// <see cref="RunOrProcessAsync(IHost, string[])"/> with the writers for stdout and stderr given, so tests can read
    /// them.
    /// </summary>
    /// <param name="host">The built host, not yet started.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="output">Where the JSON default goes, and the console that <c>--output json</c> replaces.</param>
    /// <param name="error">Where the message for misused switches goes.</param>
    /// <returns>The exit code.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="RunOrProcessAsync(IHost, string[])"/>.</exception>
    /// <exception cref="IOException">As for <see cref="RunOrProcessAsync(IHost, string[])"/>.</exception>
    internal static async Task<int> RunOrProcessAsync(IHost host, string[] args, TextWriter output, TextWriter error)
    {
        // disposed however the run ends, so it stops listening to the console's Ctrl+C
        using var interrupts = new ConsoleInterruptSource();
        return await RunOrProcessAsync(host, args, output, error, interrupts);
    }

    /// <summary>
    /// <see cref="RunOrProcessAsync(IHost, string[], TextWriter, TextWriter)"/> with the source of Ctrl+C given, so tests
    /// can press it (design D37).
    /// </summary>
    /// <param name="host">The built host, not yet started.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="output">Where the JSON default goes, and the console that <c>--output json</c> replaces.</param>
    /// <param name="error">Where the message for misused switches goes.</param>
    /// <param name="interrupts">Where Ctrl+C comes from; listened to only while a <c>-p</c> run's lines run.</param>
    /// <returns>The exit code.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="RunOrProcessAsync(IHost, string[])"/>.</exception>
    /// <exception cref="IOException">As for <see cref="RunOrProcessAsync(IHost, string[])"/>.</exception>
    internal static async Task<int> RunOrProcessAsync(
        IHost host, string[] args, TextWriter output, TextWriter error, IInterruptSource interrupts)
    {
        ArgumentNullException.ThrowIfNull(interrupts);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var arguments = ProcessArguments.Parse(args);

        if (arguments.Misuse is not null)
        {
            await error.WriteLineAsync(arguments.Misuse);
            await error.FlushAsync();
            Environment.ExitCode = ExitCodes.Usage;
            return ExitCodes.Usage;
        }

        var services = host.Services;
        var commands = services.GetService<ConsoleCommands>()
            ?? throw new InvalidOperationException(
                "Commandeer is not registered in this host: call services.AddCommandeer(assemblies) before Build().");

        // bad declarations stop the app before either branch, so -p fails as fast as the hosted pipe would; the mappings
        // are locked first, so a later MapAttach or Require throws instead of reaching the running map (F23)
        if (services.GetService<AttachSetup>() is { } setup)
        {
            setup.Seal();
            setup.Check(commands);
        }

        if (services.GetService<AttachPolicies>() is { } policies)
            await policies.CheckAsync(services);

        if (!arguments.IsProcess)
        {
            // read before the run: RunAsync disposes the host's services
            var pipe = services.GetService<AttachHostedService>();
            await host.RunAsync();

            // a pipe that could not listen stopped the host: fail as a console app fails at start (F11)
            pipe?.ListenFailure?.Throw();
            return ExitCodes.Success;
        }

        var outputs = CommandeerAppExtensions.ProcessOutputs(output, [.. services.GetServices<IOutputSink>()], arguments.OutputJson);

        // the session leaves the container to the host: it stays the app's
        await using var session = services.GetRequiredService<CommandSessionFactory>().Create(outputs, owned: null);
        var lines = arguments.Items.SelectMany(item => item.Lines());

        // Ctrl+C cancels the running line and stops the run with 130, as in a console app (D37)
        using var interrupt = new InterruptToken(interrupts);
        var code = await ProcessRunner.RunAsync(session, lines, arguments.ContinueOnFailure, interrupt.Token);
        Environment.ExitCode = code;
        return code;
    }

    /// <summary>The attach setup <c>AddAttach()</c> registered in the host's container.</summary>
    /// <param name="host">The built host.</param>
    /// <returns>The host's one setup.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The host's services have no <c>AddAttach()</c>.</exception>
    private static AttachSetup SetupOf(IHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return host.Services.GetService<AttachSetup>()
            ?? throw new InvalidOperationException(
                "The attach pipe is not registered in this host: call services.AddAttach() after AddCommandeer(...) before Build().");
    }
}
