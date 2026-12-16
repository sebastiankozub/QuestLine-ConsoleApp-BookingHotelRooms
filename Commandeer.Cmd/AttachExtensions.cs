using System.Runtime.CompilerServices;
using Commandeer.Cmd.Attach;
using Commandeer.Console;

namespace Commandeer.Cmd;

/// <summary>
/// Turns on the attach pipe of a <see cref="CommandeerApp"/> and maps what it may reach (design 6.10, 6.13): while
/// the prompt is open or an embedded session lives, a process of the same user on the same machine sends lines to the
/// running app and gets one JSON line back for each. Nothing is reachable until it is mapped; each mapping can require
/// checks of the caller (<see cref="AttachRequestBuilder.Require"/>), and handlers see the caller through
/// <see cref="ICaller"/>.
/// </summary>
/// <example>
/// <code>
/// app.EnableAttach();
/// app.MapAttach&lt;ListOrdersQuery&gt;();
/// app.MapAttach&lt;ReindexCommand&gt;().Require(caller =&gt; caller.IsInRole("ops"));
/// </code>
/// </example>
public static class AttachExtensions
{
    private static readonly ConditionalWeakTable<CommandeerApp, AttachSetup> Setups = new();

    /// <summary>
    /// Turns the attach pipe on: when the app builds its session for the prompt (<see cref="CommandeerApp.RunAsync"/>)
    /// or for a host of its own (<see cref="CommandeerApp.BuildSessionAsync"/>), a local pipe named after the app and its
    /// process id starts with it and stops when the session closes; a <c>-p</c> run opens none.
    /// <c>Commandeer:Attach:Enabled = false</c> in <see cref="Commandeer.App.AppBuilder.Configuration"/> switches it
    /// off again; configuration never switches it on. Only <c>Help()</c> and <c>Exit()</c> are reachable until requests
    /// are mapped with <see cref="MapAttach{T}"/>, <see cref="MapAttachQueries"/> or <see cref="MapAttachAll"/>.
    /// </summary>
    /// <param name="app">The app, not yet built.</param>
    /// <param name="configure">Changes the <see cref="AttachOptions"/>, such as the app's name, the operators group or the limits; none when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    public static void EnableAttach(this CommandeerApp app, Action<AttachOptions>? configure = null)
    {
        var setup = SetupOf(app);
        setup.Enabled = true;
        configure?.Invoke(setup.Options);
    }

    /// <summary>
    /// Makes the request <typeparamref name="T"/> reachable through the attach pipe; anything not mapped is refused like
    /// an unknown command. Checked when the app is built: a type that is not one of the app's commands stops it. A caller
    /// reaches it only when it passes every check of every mapping that covers it.
    /// </summary>
    /// <typeparam name="T">One of the app's request types.</typeparam>
    /// <param name="app">The app, not yet built.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The call comes after the app started running (<see cref="CommandeerApp.RunAsync"/>,
    /// <see cref="CommandeerApp.BuildSessionAsync"/>, a <c>-p</c> run): nothing is mapped (design D36).
    /// </exception>
    /// <returns>The mapping, to add checks with <see cref="AttachRequestBuilder.Require"/>.</returns>
    public static AttachRequestBuilder MapAttach<T>(this CommandeerApp app)
    {
        var setup = SetupOf(app);
        var builder = new AttachRequestBuilder { Declaration = $"MapAttach<{CSharpName.Of(typeof(T))}>()", Setup = setup };
        setup.AddBeforeSeal("MapAttach", builder.Declaration, () => setup.Mapped.Add((typeof(T), builder)));
        return builder;
    }

    /// <summary>Makes every query of the app (each <c>IQuery&lt;TResponse&gt;</c>) reachable through the attach pipe.</summary>
    /// <param name="app">The app, not yet built.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The call comes after the app started running (<see cref="CommandeerApp.RunAsync"/>,
    /// <see cref="CommandeerApp.BuildSessionAsync"/>, a <c>-p</c> run): nothing is mapped (design D36).
    /// </exception>
    /// <returns>The mapping, to add checks with <see cref="AttachRequestBuilder.Require"/>.</returns>
    public static AttachRequestBuilder MapAttachQueries(this CommandeerApp app)
    {
        var setup = SetupOf(app);
        var builder = new AttachRequestBuilder { Declaration = "MapAttachQueries()", Setup = setup };
        setup.AddBeforeSeal("MapAttach", builder.Declaration, () => setup.Queries.Add(builder));
        return builder;
    }

    /// <summary>
    /// Makes every request of the app reachable through the attach pipe, commands included: for local tools where
    /// that is the point. Explicit, never the default.
    /// </summary>
    /// <param name="app">The app, not yet built.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The call comes after the app started running (<see cref="CommandeerApp.RunAsync"/>,
    /// <see cref="CommandeerApp.BuildSessionAsync"/>, a <c>-p</c> run): nothing is mapped (design D36).
    /// </exception>
    /// <returns>The mapping, to add checks with <see cref="AttachRequestBuilder.Require"/>.</returns>
    public static AttachRequestBuilder MapAttachAll(this CommandeerApp app)
    {
        var setup = SetupOf(app);
        var builder = new AttachRequestBuilder { Declaration = "MapAttachAll()", Setup = setup };
        setup.AddBeforeSeal("MapAttach", builder.Declaration, () => setup.All.Add(builder));
        return builder;
    }

    /// <summary>The attach setup of <paramref name="app"/>, created and hooked into it on first use, with <see cref="ICaller"/> registered.</summary>
    /// <param name="app">The app.</param>
    /// <returns>The one setup of this app.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    internal static AttachSetup SetupOf(CommandeerApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return Setups.GetValue(app, created =>
        {
            var setup = new AttachSetup(() => created.Configuration);
            created.AddSessionHook(setup);
            Caller.Register(created.Services);
            return setup;
        });
    }
}
