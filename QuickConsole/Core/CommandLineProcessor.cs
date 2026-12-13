using Microsoft.Extensions.Options;
using QuickConsole.Abstractions;
using QuickConsole.Commands;
using QuickConsole.Options;

namespace QuickConsole.Core;

internal class CommandLineProcessor
{
    private readonly ILineCommandParser _parser;
    private readonly CommandRegistry _registry;

    private readonly string _helpCommand;
    private readonly string _exitCommand;

    private readonly Action<int>? _closeApplicationAction;

    private readonly IServiceProvider _serviceProvider;

    public CommandLineProcessor(ILineCommandParser parser,
        CommandRegistry registry,
        IOptions<UserInterfaceCommandsOptions> userInterfaceCommandsOptions, Action<int>? closeApplicationAction, IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;

        _parser = parser;
        _registry = registry;

        _helpCommand = userInterfaceCommandsOptions.Value.Help ?? nameof(UserInterfaceCommandsOptions.Help);
        _exitCommand = userInterfaceCommandsOptions.Value.Exit ?? nameof(UserInterfaceCommandsOptions.Exit);

        _closeApplicationAction = closeApplicationAction;
    }

    public async Task<CommandLineProcessorResult> ProcessCommandAsync(string commandLine)
    {
        var (givenCommand, givenParameters) = _parser.Parse(commandLine);

        if (string.IsNullOrEmpty(commandLine))
            return new ExitCommandLineProcessorResult(givenCommand, _closeApplicationAction);

        // LineCommandParser signals a malformed line with an empty command name
        if (string.IsNullOrEmpty(givenCommand))
            return new InvalidFormatCommandLineProcessorResult(_helpCommand);

        if (givenCommand == _helpCommand)
            return new HelpCommandLineProcessorResult(_registry.Names);

        if (givenCommand == _exitCommand)
            return new ExitCommandLineProcessorResult(givenCommand, _closeApplicationAction);

        var command = _registry.Find(givenCommand);
        if (command is null)
            return new NotResolvedCommandLineProcessorResult(commandLine);

        var result = await ExecuteAsync(command, givenParameters);

        return result.IsSuccess
            ? new CommandLineProcessorResult { Success = true, Result = result.Value }
            : new CommandLineProcessorResult { Success = false, Error = result.Error, ExceptionMessage = result.Error.ToString() };
    }

    private async Task<Result<string>> ExecuteAsync(CommandDescriptor command, string[] parameters)
    {
        try
        {
            var request = ArgumentBinder.Bind(command, parameters);

            return request.IsFailure
                ? Result.Failure<string>(request.Error)
                : await command.Executor.ExecuteAsync(request.Value, _serviceProvider, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // binding and formatting run outside the dispatcher's own exception handling
            return Error.Unexpected(ex.Message);
        }
    }
}
