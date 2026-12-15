using Commandeer.Cmd;
using Commandeer.Cmd.Attach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commandeer.Asp;

/// <summary>
/// Turns on the attach pipe of a generic-host or ASP.NET app (design 6.11, D35): after
/// <c>services.AddCommandeer(assemblies)</c>, <c>.AddAttach()</c> runs the pipe as a hosted service that listens once the
/// host has started (<c>IHostApplicationLifetime.ApplicationStarted</c>) and stops with the host. What the pipe may
/// reach is mapped on the built host with <see cref="CommandeerHostExtensions.MapAttach{T}"/>,
/// <see cref="CommandeerHostExtensions.MapAttachQueries"/> or <see cref="CommandeerHostExtensions.MapAttachAll"/>.
/// </summary>
/// <example>
/// <code>
/// builder.Services.AddCommandeer(typeof(PendingOrdersQuery).Assembly).AddAttach();
/// var app = builder.Build();
/// app.MapAttach&lt;PendingOrdersQuery&gt;();
/// await app.RunOrProcessAsync(args);
/// </code>
/// </example>
public static class AttachServiceCollectionExtensions
{
    /// <summary>
    /// Registers the attach pipe as a hosted service, its settings and <see cref="ICaller"/> (the remote caller of the
    /// line a handler runs, else the process's own user), and authorization (<c>AddAuthorizationCore()</c>, keeping the
    /// app's own policies) for <see cref="AttachAuthorizationExtensions.RequireAuthorization"/>. The pipe, named after
    /// <see cref="AttachOptions.AppName"/> and the process id as for a console app, starts listening once the host has
    /// started, never for a <c>-p</c> run
    /// (<see cref="CommandeerHostExtensions.RunOrProcessAsync(IHost, string[])"/>), and stops with the host: a line
    /// already running keeps its caller until it ends (F18). Its lines run in a session of their own with the
    /// <see cref="Commandeer.Console.IOutputSink"/> services of the container as outputs.
    /// <c>Commandeer:Attach:Enabled = false</c> in the host's <see cref="IConfiguration"/> switches it off; configuration
    /// never switches it on. Only <c>Help()</c> and <c>Exit()</c> are reachable until requests are mapped.
    /// </summary>
    /// <param name="services">The host's services, with <c>AddCommandeer</c> called on them.</param>
    /// <param name="configure">
    /// Changes the <see cref="AttachOptions"/>, such as the app's name, the operators group or the limits; none when
    /// null. Checked when the host starts or <c>RunOrProcessAsync</c> runs.
    /// </param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// <c>AddAttach</c> was already called on <paramref name="services"/>.
    /// </exception>
    public static IServiceCollection AddAttach(this IServiceCollection services, Action<AttachOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(service => service.ServiceType == typeof(AttachSetup)))
            throw new InvalidOperationException("AddAttach was already called on this container: call it once.");

        services.AddSingleton(provider =>
        {
            var setup = new AttachSetup(provider.GetService<IConfiguration>) { Enabled = true, IsHost = true };
            configure?.Invoke(setup.Options);
            return setup;
        });
        Caller.Register(services);
        // the policies RequireAuthorization names, run by the app's own IAuthorizationService (D35)
        services.AddAuthorizationCore();
        services.AddSingleton<AttachPolicies>();
        // one instance, as hosted service and by its type, so RunOrProcessAsync can read its listen failure
        services.AddSingleton<AttachHostedService>();
        services.AddHostedService(provider => provider.GetRequiredService<AttachHostedService>());

        return services;
    }
}
