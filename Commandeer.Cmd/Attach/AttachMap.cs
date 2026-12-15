using System.Security.Claims;
using Commandeer.Console;
using Commandeer.Console.Commands;
using Commandeer.Console.Core;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The requests the attach pipe may reach, checked against the app's commands at startup: the mapped ones, each with
/// the mappings (<see cref="AttachRequestBuilder"/>) that cover it, plus <c>Help</c> and <c>Exit</c>, which are always
/// reachable and need no check (design D31, D32). Parsing with <see cref="Commands"/> refuses everything else as an
/// unknown command, with "did you mean" only among the mapped ones; <see cref="CheckLineAsync"/> runs the checks of one
/// line's request type within what is left of the line's timeout (D36), and <see cref="ForAsync"/> gives what one caller
/// may run now. Checks run for each line, never cached (D34), and are awaited, so a check waiting for I/O holds no
/// thread (D35).
/// </summary>
internal sealed class AttachMap
{
    private readonly IReadOnlyDictionary<Type, IReadOnlyList<AttachRequestBuilder>> _mappings;
    private readonly IReadOnlyDictionary<Type, string> _names;

    /// <summary>Each mapped command on its own, to find the type of a line that names it but does not parse.</summary>
    private readonly IReadOnlyDictionary<Type, ConsoleCommands> _single;

    private AttachMap(
        ConsoleCommands commands, IReadOnlyDictionary<Type, IReadOnlyList<AttachRequestBuilder>> mappings,
        IReadOnlyDictionary<Type, string> names)
    {
        Commands = commands;
        _mappings = mappings;
        _names = names;
        _single = mappings.Keys.ToDictionary(type => type, type => commands.Restrict([type]));
    }

    /// <summary>The mapped commands with their aliases, <c>Help</c> and <c>Exit</c> included.</summary>
    public ConsoleCommands Commands { get; }

    /// <summary>Builds the map of <paramref name="setup"/> for the app's <paramref name="commands"/>.</summary>
    /// <param name="commands">The app's commands, the built-in ones included.</param>
    /// <param name="setup">What the app mapped.</param>
    /// <returns>The map.</returns>
    /// <exception cref="InvalidOperationException">A type mapped with <c>MapAttach&lt;T&gt;()</c> is not one of the app's commands.</exception>
    public static AttachMap Create(ConsoleCommands commands, AttachSetup setup)
    {
        var known = commands.Descriptors.ToDictionary(command => command.RequestType);

        var unknown = setup.Mapped.Select(mapped => mapped.Type).FirstOrDefault(type => !known.ContainsKey(type));
        if (unknown is not null)
            throw new InvalidOperationException(
                $"MapAttach<{CSharpName.Of(unknown)}>(): {unknown.FullName} is not a command of this app. Map one of the public request types it scans.");

        var mappings = new Dictionary<Type, IReadOnlyList<AttachRequestBuilder>>();
        foreach (var command in known.Values)
        {
            var type = command.RequestType;
            if (type == typeof(HelpCommand) || type == typeof(ExitCommand))
            {
                mappings[type] = [];
                continue;
            }

            // every mapping that covers the type: one by one, as a query, as any request
            var covering = setup.Mapped.Where(mapped => mapped.Type == type).Select(mapped => mapped.Builder)
                .Concat(IsQuery(type) ? setup.Queries : [])
                .Concat(setup.All)
                .ToList();

            if (covering.Count > 0)
                mappings[type] = covering;
        }

        var names = known.Values.ToDictionary(command => command.RequestType, command => command.Name);
        return new AttachMap(commands.Restrict(mappings.Keys), mappings, names);
    }

    /// <summary>
    /// What <paramref name="caller"/> may run now: the mapped commands whose every covering mapping admits it, with
    /// <c>Help</c> and <c>Exit</c>; a remote <c>Help()</c> lists these, and an unknown line's "did you mean" suggests only
    /// among them (design D31). It starts the checks of every mapped type at once, so the server calls it only for those
    /// lines, and waits for them all no longer than <paramref name="bound"/> (F23): a check not done by then counts as
    /// not passed, so its type is left out, while a check already done, such as every
    /// <see cref="AttachRequestBuilder.Require"/>, keeps its verdict. The checks left behind are not cancelled; the
    /// listing only stops waiting for them.
    /// </summary>
    /// <param name="caller">The connection's caller.</param>
    /// <param name="bound">
    /// How long the listing waits for the checks, counted from this call: the line timeout
    /// (<see cref="AttachOptions.LineTimeout"/>); <see cref="Timeout.InfiniteTimeSpan"/> waits for every check.
    /// </param>
    /// <param name="stopping">The server's stop: the listing ends at once, without a list.</param>
    /// <returns>A task that completes with the commands, for parsing, and the list <c>Help()</c> answers with.</returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="stopping"/> was cancelled before the listing ended.
    /// </exception>
    public async Task<(ConsoleCommands Commands, IReadOnlyList<CommandInfo> Help)> ForAsync(
        ClaimsPrincipal caller, TimeSpan bound, CancellationToken stopping)
    {
        using var waiting = Bounded(bound, stopping);

        // every type's checks start before any wait, so one slow check does not use up the bound of those after it
        var started = _mappings.Select(mapping => (Type: mapping.Key, Admits: AdmitsAllAsync(mapping.Value, caller)))
            .ToList();
        var allowed = new List<Type>();
        foreach (var (type, admits) in started)
        {
            stopping.ThrowIfCancellationRequested();
            if (await WithinAsync(admits, waiting.Token, stopping) == LineCheck.Passed)
                allowed.Add(type);
        }

        var commands = Commands.Restrict(allowed);
        var help = commands.All.OrderBy(c => c.Name is "Help" ? 1 : c.Name is "Exit" ? 2 : 0).ToList().AsReadOnly();
        return (commands, help);
    }

    /// <summary>
    /// Whether <paramref name="caller"/> passes every check of every mapping that covers <paramref name="type"/>: the
    /// checks of one line, run when that line arrives (design D34), waited for no longer than <paramref name="bound"/>
    /// (D36). A check not done by then is <see cref="LineCheck.Unfinished"/>, which the server refuses with its own
    /// message; the check is not cancelled, the line only stops waiting for it. A verdict already in is kept, also when
    /// the bound has run out. <c>Help</c> and <c>Exit</c> need none.
    /// </summary>
    /// <param name="type">The line's request type, one of the mapped ones.</param>
    /// <param name="caller">The connection's caller.</param>
    /// <param name="bound">
    /// How long the line may still wait: what is left of <see cref="AttachOptions.LineTimeout"/> since the request's
    /// first byte, zero or less when nothing is left; <see cref="Timeout.InfiniteTimeSpan"/> waits for every check.
    /// </param>
    /// <param name="stopping">The server's stop: the wait ends at once, without a verdict.</param>
    /// <returns>
    /// A task that completes with <see cref="LineCheck.Passed"/>, <see cref="LineCheck.Failed"/> when the type is not
    /// mapped or a check fails or throws, or <see cref="LineCheck.Unfinished"/>.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="stopping"/> was cancelled before the checks were done.
    /// </exception>
    public async Task<LineCheck> CheckLineAsync(Type type, ClaimsPrincipal caller, TimeSpan bound, CancellationToken stopping)
    {
        if (!_mappings.TryGetValue(type, out var covering))
            return LineCheck.Failed;

        using var waiting = Bounded(bound, stopping);
        return await WithinAsync(AdmitsAllAsync(covering, caller), waiting.Token, stopping);
    }

    /// <summary>
    /// The mapped request type a line names, also when its arguments do not parse, so a caller who may not run it is
    /// refused by name before it is told what is wrong with the arguments.
    /// </summary>
    /// <param name="line">The line as sent.</param>
    /// <returns>The type, or null when the line names no mapped command or is malformed.</returns>
    public Type? TypeOf(string line)
    {
        var parsed = Commands.Parse(line);
        if (parsed.IsSuccess)
            return parsed.Value.GetType();
        if (parsed.Error.Code is ConsoleCommands.UnknownCommandCode or ConsoleCommands.InvalidFormatCode)
            return null;

        // the name is a mapped command's: the one whose own parse knows it
        return _single.FirstOrDefault(single => single.Value.Parse(line) is var own
            && (own.IsSuccess || own.Error.Code != ConsoleCommands.UnknownCommandCode)).Key;
    }

    /// <summary>The command name of a request type, as <c>Help()</c> lists it.</summary>
    /// <param name="type">A request type of the app.</param>
    /// <returns>The name, or the type's name when it is not a command.</returns>
    public string NameOf(Type type) => _names.TryGetValue(type, out var name) ? name : type.Name;

    /// <summary>
    /// Whether <paramref name="caller"/> passes every mapping in <paramref name="covering"/>, one after another.
    /// </summary>
    /// <param name="covering">The mappings that cover one request type.</param>
    /// <param name="caller">The connection's caller.</param>
    /// <returns>A task that completes with false at the first mapping that refuses.</returns>
    private static async Task<bool> AdmitsAllAsync(IReadOnlyList<AttachRequestBuilder> covering, ClaimsPrincipal caller)
    {
        foreach (var builder in covering)
        {
            if (!await builder.AdmitsAsync(caller))
                return false;
        }

        return true;
    }

    /// <summary>
    /// A wait that <paramref name="stopping"/> cancels, and the end of <paramref name="bound"/> too. A bound already run
    /// out cancels at once: <c>CancelAfter</c>'s timer would let the first wait begin first.
    /// </summary>
    /// <param name="bound">How long to wait; zero or less cancels now, <see cref="Timeout.InfiniteTimeSpan"/> never.</param>
    /// <param name="stopping">The server's stop.</param>
    /// <returns>The source of the wait's token, for the caller to dispose.</returns>
    private static CancellationTokenSource Bounded(TimeSpan bound, CancellationToken stopping)
    {
        var waiting = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        if (bound == Timeout.InfiniteTimeSpan)
            return waiting;

        if (bound <= TimeSpan.Zero)
            waiting.Cancel();
        else
            waiting.CancelAfter(bound);
        return waiting;
    }

    /// <summary>
    /// The verdict of <paramref name="admits"/> once it is done, or <see cref="LineCheck.Unfinished"/> once
    /// <paramref name="waiting"/> is cancelled first: a check that cannot decide in time refuses, as one that faults does
    /// (F20). A verdict already in is kept even when the bound has run out.
    /// </summary>
    /// <param name="admits">The checks of one type, already started.</param>
    /// <param name="waiting">Cancelled when the bound runs out or the server stops.</param>
    /// <param name="stopping">The server's stop, told apart from the bound.</param>
    /// <returns>
    /// A task that completes with the verdict, or <see cref="LineCheck.Unfinished"/> when the bound ran out first.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was cancelled first.</exception>
    private static async Task<LineCheck> WithinAsync(Task<bool> admits, CancellationToken waiting, CancellationToken stopping)
    {
        try
        {
            return await admits.WaitAsync(waiting) ? LineCheck.Passed : LineCheck.Failed;
        }
        catch (OperationCanceledException) when (waiting.IsCancellationRequested)
        {
            stopping.ThrowIfCancellationRequested();
            if (!admits.IsCompletedSuccessfully)
                return LineCheck.Unfinished;
            return admits.Result ? LineCheck.Passed : LineCheck.Failed;
        }
    }

    private static bool IsQuery(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>));
}

/// <summary>
/// The verdict of one line's checks (<see cref="AttachMap.CheckLineAsync"/>): passed, failed, or not done within the
/// line's timeout (design D36).
/// </summary>
internal enum LineCheck
{
    /// <summary>Every check that covers the line's request type passed.</summary>
    Passed,

    /// <summary>A check failed or threw, or the type is not mapped: the caller is refused by name.</summary>
    Failed,

    /// <summary>A check was still running when the bound ran out: refused with the timeout's own message.</summary>
    Unfinished,
}
