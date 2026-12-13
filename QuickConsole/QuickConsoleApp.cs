using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuickConsole.Core;
using QuickConsole.Cqrs;

namespace QuickConsole;

/// <summary>
/// Builds and runs a console app: startup arguments, services, CQRS handlers and the prompt loop.
/// </summary>
public sealed class QuickConsoleApp
{
    private readonly IConfiguration _arguments;
    private readonly List<Func<IServiceProvider, Task>> _startup = [];

    private QuickConsoleApp(string[] args) => _arguments = new ConfigurationBuilder().AddCommandLine(args).Build();

    public static QuickConsoleApp CreateBuilder(string[] args) => new(args);

    public IServiceCollection Services { get; } = new ServiceCollection();

    /// <summary>For the app's own settings files.</summary>
    public ConfigurationManager Configuration { get; } = new();

    /// <summary>Command name to alias. <c>Help</c> and <c>Exit</c> can be aliased too.</summary>
    public IDictionary<string, string> Aliases { get; } = new Dictionary<string, string>();

    /// <summary>Where command lines are read from.</summary>
    public TextReader Input { get; set; } = Console.In;

    /// <summary>The value of <c>--name value</c> on the command line; throws when it is missing.</summary>
    public string RequiredArgument(string name) =>
        _arguments[name] is { Length: > 0 } value
            ? value
            : throw new ArgumentException($"Missing required argument --{name} <value>.");

    /// <summary>Work to finish before the first prompt, such as loading data.</summary>
    public QuickConsoleApp OnStart(Func<IServiceProvider, Task> action)
    {
        _startup.Add(action);
        return this;
    }

    /// <summary>Runs until the user leaves.</summary>
    /// <param name="assemblies">
    /// Where requests, handlers and validators are. Public request types become commands. Defaults to the assembly of <typeparamref name="TShell"/>.
    /// </param>
    public async Task RunAsync<TShell>(params Assembly[] assemblies) where TShell : class, IConsoleShell
    {
        if (assemblies.Length == 0)
            assemblies = [typeof(TShell).Assembly];

        // only public request types become commands
        var types = assemblies.Distinct()
            .SelectMany(a => a.GetExportedTypes())
            .Append(typeof(HelpCommand))
            .Append(typeof(ExitCommand));

        // built now, so that bad command declarations stop the app before it starts
        Services.AddSingleton(new ConsoleCommands(types, new Dictionary<string, string>(Aliases)));
        Services.AddQuickCqrs(assemblies);
        Services.TryAddSingleton<TShell>();      // the app may have registered its own instance

        await using var provider = Services.BuildServiceProvider();

        foreach (var action in _startup)
            await action(provider);

        var loop = new ConsoleLoop(Input, provider.GetRequiredService<ConsoleCommands>(), provider.GetRequiredService<TShell>());
        await loop.RunAsync();
    }
}
