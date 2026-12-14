using System.Runtime.CompilerServices;
using Commandeer.Cmd.Attach;
using Commandeer.Console;

namespace Commandeer.Cmd;

/// <summary>
/// Turns on the attach pipe of a <see cref="CommandeerApp"/> and maps what it may reach (design 6.10, 6.13): while
/// the prompt is open or an embedded session lives, a process of the same user on the same machine sends lines to the
/// running app and gets one JSON line back for each. Nothing is reachable until it is mapped.
/// </summary>
/// <example>
/// <code>
/// app.EnableAttach();
/// app.MapAttach&lt;ListOrdersQuery&gt;();
/// </code>
/// </example>
public static class AttachExtensions
{
    private static readonly ConditionalWeakTable<CommandeerApp, AttachSetup> Setups = new();

    /// <summary>
    /// Turns the attach pipe on: when the app builds its session for the prompt (<see cref="CommandeerApp.RunAsync"/>)
    /// or for a host of its own (<see cref="CommandeerApp.BuildSessionAsync"/>), a local pipe named after the app and its
    /// process id starts with it and stops when the session closes; a <c>-p</c> run opens none.
    /// <c>Commandeer:Attach:Enabled = false</c> in <see cref="CommandeerApp.Configuration"/> switches it off again;
    /// configuration never switches it on. Only <c>Help()</c> and <c>Exit()</c> are reachable until requests are mapped
    /// with <see cref="MapAttach{T}"/>, <see cref="MapAttachQueries"/> or <see cref="MapAttachAll"/>.
    /// </summary>
    /// <param name="app">The app, not yet built.</param>
    /// <param name="configure">Changes the <see cref="AttachOptions"/>, such as the app's name; none when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    public static void EnableAttach(this CommandeerApp app, Action<AttachOptions>? configure = null)
    {
        var setup = SetupOf(app);
        setup.Enabled = true;
        configure?.Invoke(setup.Options);
    }

    /// <summary>
    /// Makes the request <typeparamref name="T"/> reachable through the attach pipe; anything not mapped is refused like
    /// an unknown command. Checked when the app is built: a type that is not one of the app's commands stops it.
    /// </summary>
    /// <typeparam name="T">One of the app's request types.</typeparam>
    /// <param name="app">The app, not yet built.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    public static void MapAttach<T>(this CommandeerApp app) => SetupOf(app).Mapped.Add(typeof(T));

    /// <summary>Makes every query of the app (each <c>IQuery&lt;TResponse&gt;</c>) reachable through the attach pipe.</summary>
    /// <param name="app">The app, not yet built.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    public static void MapAttachQueries(this CommandeerApp app) => SetupOf(app).AllQueries = true;

    /// <summary>
    /// Makes every request of the app reachable through the attach pipe, commands included: for local tools where
    /// that is the point. Explicit, never the default.
    /// </summary>
    /// <param name="app">The app, not yet built.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    public static void MapAttachAll(this CommandeerApp app) => SetupOf(app).AllRequests = true;

    /// <summary>The attach setup of <paramref name="app"/>, created and hooked into it on first use.</summary>
    /// <param name="app">The app.</param>
    /// <returns>The one setup of this app.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    internal static AttachSetup SetupOf(CommandeerApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return Setups.GetValue(app, created =>
        {
            var setup = new AttachSetup(created);
            created.AddSessionHook(setup);
            return setup;
        });
    }
}
