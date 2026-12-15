using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Commandeer.Console;

/// <summary>
/// Creates <see cref="ICommandSession"/>s from the services
/// <see cref="CommandeerServiceCollectionExtensions.AddCommandeer(IServiceCollection, Assembly[])"/> registered, so
/// any host with an <see cref="IServiceProvider"/> (a form, an ASP.NET app, a test) gets the same session as the
/// console app.
/// </summary>
/// <remarks>
/// Resolve it from the provider the app built. Each session has its own outputs and runs one line at a time; the
/// provider stays the app's: disposing the session does not dispose it.
/// </remarks>
public interface ICommandSessionFactory
{
    /// <summary>
    /// Creates a session whose outcomes go to <paramref name="outputs"/>, in this order. With none, the outcomes are
    /// only returned by <see cref="ICommandSession.ExecuteAsync"/>: an embedded session writes nothing anywhere itself.
    /// </summary>
    /// <param name="outputs">Where outcomes go, for example an <see cref="EventSink"/> or a <see cref="TextSink"/>.</param>
    /// <returns>A new, open session.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outputs"/> or one of its items is null.</exception>
    ICommandSession CreateSession(params IOutputSink[] outputs);
}
