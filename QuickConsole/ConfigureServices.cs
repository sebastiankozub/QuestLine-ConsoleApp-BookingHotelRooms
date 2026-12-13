using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;

using QuickConsole.Configuration;
using QuickConsole.Core;
using QuickConsole.Commands;
using QuickConsole.Cqrs;
using QuickConsole.Options;
using QuickConsole.RunCommand;
using System;
using Microsoft.Extensions.Options;
using System.Reflection;

namespace QuickConsole;

public static class ConfigureServices
{
    public static IServiceCollection AddQuickConsole(this IServiceCollection services, Action<int> exitLineCommand, string[] args, ConsoleConfiguration? quickConsoleConfiguration = null)
    {
        services.AddSingleton<QuickEntryPoint>(sp =>
            {
                var argsManager = sp.GetService<RunCommandArgsManager>();

                if (argsManager != null)                
                    return new QuickEntryPoint(argsManager);                

                return new QuickEntryPoint();
            });


        // CORE
        services
            .AddSingleton<ILineCommandParser, LineCommandParser>()
            .AddSingleton<ConsoleBookingAppArgsParser>()
            .AddSingleton(new Action<int>(exitLineCommand))
            .AddSingleton<CommandLineProcessor>();





        if (quickConsoleConfiguration is not null)
        {
            if (quickConsoleConfiguration.UseRunCommandArgsManager)
                services
                    .AddQuickRunCommandArgs(Environment.GetCommandLineArgs())
                    .AddSingleton(sp => {
                        var options = new ConsoleAppArgs { args = args };
                        return options;
                    });
        }




        return services;
    }

    /// <summary>
    /// Turns the requests found in <paramref name="assemblies"/> into console commands and registers
    /// their handlers, validators and result formatters.
    /// </summary>
    public static IServiceCollection AddQuickHandlers(this IServiceCollection services, params Assembly[] assemblies)
    {
        services.AddQuickCqrs(assemblies);
        services.AddSingleton<ConsoleAppInterface>();

        var types = assemblies.Distinct().SelectMany(a => a.GetTypes()).ToArray();

        foreach (var type in types.Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }))
        {
            foreach (var contract in type.GetInterfaces()
                         .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IResultFormatter<,>)))
                services.AddTransient(contract, type);
        }

        services.AddSingleton(sp => new CommandRegistry(types, sp.GetService<IOptions<CommandAliasOptions>>()?.Value.Aliases));

        return services;
    }

    public static IServiceCollection AddQuickRunCommandArgs(this IServiceCollection services, string[] consoleRunArgs)
    {
        services.AddSingleton(sp => {
            var options = new QuickRunCommandArgs { args = consoleRunArgs };
            return options;
        });
        services.AddSingleton<IQuickRunCommandnArgsParser>(sp => 
            new RunCommandArgsParser(sp.GetRequiredService<QuickRunCommandArgs>(), "--"));
        services.AddSingleton<RunCommandArgsManager>();

        return services;
    }


    /// <summary>
    /// Add QuickConsole options if you defined them in your configuration files already built.
    /// </summary>
    /// <param name="configuration"></param>
    /// <returns></returns>
    public static IServiceCollection AddQuickOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<UserInterfaceOptions>()
            .Bind(configuration.GetSection(UserInterfaceOptions.UserInterfaceSegmentName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<UserInterfaceCommandsOptions>()
            .Bind(configuration.GetSection(UserInterfaceCommandsOptions.CommandsSegmentName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // every other entry of the same section is "command name": "alias"
        services.Configure<CommandAliasOptions>(options =>
        {
            foreach (var entry in configuration.GetSection(UserInterfaceCommandsOptions.CommandsSegmentName).GetChildren())
            {
                var builtIn = entry.Key is nameof(UserInterfaceCommandsOptions.Help) or nameof(UserInterfaceCommandsOptions.Exit);
                if (!builtIn && !string.IsNullOrWhiteSpace(entry.Value))
                    options.Aliases[entry.Key] = entry.Value;
            }
        });

        return services;
    }

    /// <summary>
    /// Add QuickConsole options if you defined them in separate configuration file.
    /// </summary>
    /// <param name="quickConsoleOptionsFilename">QuickConsole .json configuration file</param>
    /// <returns></returns>
    public static IServiceCollection AddQuickOptions(this IServiceCollection services, string quickConsoleOptionsFilename)
    {
        // built own configbuilder and configuration from separated file + bind to ioptions

        return services;
    }

    /// <summary>
    /// AddQuickConsole options if you defined them in a <see cref="QuickConsoleConfiguration"/>.
    /// </summary>
    /// <param name="services"></param>
    /// <param name="quickConsoleOptions"></param>
    /// <returns></returns>
    public static IServiceCollection AddQuickOptions(this IServiceCollection services, QuickConsoleConfiguration quickConsoleOptions)
    {
        // built own configbuilder and configuration from separated file

        return services;
    }

    public static async Task RunQuickConsole(this ServiceProvider serviceProvider)
    {
        // RUN
        var consoleAppInterface = serviceProvider.GetRequiredService<ConsoleAppInterface>();
        await consoleAppInterface.RunInterfaceAsync();
    }



}
