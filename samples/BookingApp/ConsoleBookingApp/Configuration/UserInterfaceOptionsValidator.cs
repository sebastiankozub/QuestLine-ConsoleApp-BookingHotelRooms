using FluentValidation;

namespace ConsoleBookingApp.Configuration;

/// <summary>
/// The rules for <see cref="UserInterfaceOptions"/>: a prompt is required. The app's assembly scan registers it (the
/// scan finds internal validators too, so it stays internal), and the build runs it before the app starts, so an empty
/// <c>--UserInterface:CommandPrompt=</c> stops the app with exit code 64 (P9).
/// </summary>
internal sealed class UserInterfaceOptionsValidator : AbstractValidator<UserInterfaceOptions>
{
    /// <summary>Sets the rule: <see cref="UserInterfaceOptions.CommandPrompt"/> is not empty.</summary>
    public UserInterfaceOptionsValidator() => RuleFor(o => o.CommandPrompt).NotEmpty();
}
