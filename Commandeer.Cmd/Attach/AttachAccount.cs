namespace Commandeer.Cmd.Attach;

/// <summary>
/// The app account the <c>-r</c> client trusts besides its own (R11, design D35), from <c>--app-account</c> or
/// <see cref="AttachOptions.AppAccount"/>: an app that runs under another account (an IIS pool, a Windows service, a
/// systemd user) owns its pipe as that account. Resolved once per run by <see cref="AttachEndpoint.ResolveAccount"/>, and
/// compared by <see cref="AttachEndpoint.IsTrusted(int, string, int, string, string?)"/>.
/// </summary>
/// <param name="Name">The name as it was given, for the client's messages.</param>
/// <param name="Owner">
/// What the owner of a pipe of this account reads as: the account's SID value on Windows (<c>S-1-5-...</c>), its uid in
/// decimal on Linux.
/// </param>
/// <param name="SocketFolder">
/// On Linux the account's socket folder, <c>/tmp/commandeer-&lt;uid&gt;</c>, which the client lists beside its own; null
/// on Windows, where pipe names are machine-wide.
/// </param>
internal sealed record AttachAccount(string Name, string Owner, string? SocketFolder);
