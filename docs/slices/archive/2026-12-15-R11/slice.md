# R11 `-r` against an app under another account

Status: done
Plan row: | R11 `-r` against an app under another account | Design D30 admits the operators group in the server only: the `-r` client trusts only a pipe owned by its own account (Linux: a peer running as it), so an operator in the group cannot use `-r` against an app that runs under another account (IIS, a Windows service, a systemd user). Add a client option that names the app account the client also trusts, and keep the squatting check (the pipe's server process is the chosen pid, and its owner is that named account). The owner decides the option's name and form (an `AttachOptions` property, a switch, or both) before the slice starts; R8's night run left it open (2026-12-14). Decided before the M4 night run (design D35): `AttachOptions.AppAccount` and the `-r` switch `--app-account <name>` (the switch wins); misuse gives 64 (no value, without `-r`, written with `=`); a name that does not resolve gives "Unknown account '<name>' given to --app-account." and 64. Windows compares the pipe owner's SID with the account's; Linux compares the peer's uid with the account's (`getpwnam`) and also lists `/tmp/commandeer-<uid>/` of that account ("No running <app> found for this user or for <account> (cannot open /tmp/commandeer-<uid>: <reason>)." and 70 when it cannot be opened and nothing is found). The real cross-account test runs the app as WSL's `commandeer-app` through `sudo -n -u commandeer-app`, `[Platform("Linux")]` and inconclusive (`Assume.That`) where that account is missing. | S | R8 | tests: with the option, a pipe owned by the named account is used; without it, refused as today; a pipe owned by a third account is refused either way; the misuse and unknown-name messages with 64; on Linux the real cross-account test passes in `nightctl gate -Linux`; open manual check (owner): an IIS pool driven with `--app-account`. |

## Goal

A member of an app's operators group can drive an app that runs under another account (an IIS pool, a Windows
service, a systemd user) with the framework's own client, `app -r "Line()" --app-account <account>` (or
`AttachOptions.AppAccount` set in code), while a pipe that is not that app's process, or that belongs to any third
account, still gets nothing.

## Out of scope

- The server side: the operators group's ACL and socket group are R1/R8's and do not change (D30).
- Trusting a whole group or several accounts: one named account only (D35).
- The weather web sample and its `-r` tests (W1, W3); the IIS run itself is an open manual check for the owner.
- `--watch` (R7, M9).
- Any change to `-p`: `--app-account` is a `-r` switch only (with `-p` it is a misuse).

## Segment and rules

Segment: `Commandeer.Cmd` (the `-r` client, `ClientArguments`, `ProcessArguments`, `AttachEndpoint`,
`UnixAccounts`, `AttachOptions`), `Commandeer.Console` (`CommandeerSwitches`, so `CreateBuilder` and
`WithoutOwnArguments` leave the new switch out), and `Commandeer.Asp.TestHost`/`Commandeer.Asp.Tests` for the real
cross-account test.

Rules that apply:

- The client trusts a pipe only when its server process is the chosen pid **and** its owner (Linux: the peer's
  uid) is the client's own account or, when given, the named app account. Nothing is sent before that check (D30, R8).
- Misuse is 64, reported left to right under D27's, D34's and F16's rules, one message, nothing connected.
- A name that does not resolve is found before anything is connected (64), like a bad declaration at startup.
- The framework never writes to the console itself: messages go to the client's error writer as today.
- Framework tests do not reference `samples/`.
- OS-specific tests use `[Platform("Win")]` / `[Platform("Linux")]` (D33); the trust decision is tested through a
  seam on every job (D35).
- No new package or dependency: `NTAccount.Translate` (in the BCL) on Windows, `getpwnam_r` from libc on Linux,
  beside the libc calls `UnixAccounts` already makes.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a running app with attach on (own account) | `-r "Note(a)" --app-account <own account name>` (Windows `DOMAIN\user`, Linux the user name) | the line runs, reply on stdout, 0: the own account is still trusted and the named one resolves | `AttachClientTests.App_account_of_own_user_runs_the_line` (`[Platform("Win")]` and `[Platform("Linux")]` cases) | [x] |
| 2 | `AttachOptions.AppAccount = "a"` in code and `--app-account b` on the command line | the client reads its settings | the account trusted is `b`: the switch wins | `AttachClientTests.App_account_switch_wins_over_the_option` | [x] |
| 3 | the trust seam, a server process equal to the chosen pid | its owner is the client's own account, with or without an app account | trusted | `AttachEndpointTests.Trust_decision` (row) | [x] |
| 4 | the trust seam, server pid equal | the owner is the named app account | trusted with the app account given; refused without it (as today) | `AttachEndpointTests.Trust_decision` (rows) | [x] |
| 5 | the trust seam, server pid equal | the owner is a third account | refused, with or without an app account | `AttachEndpointTests.Trust_decision` (rows) | [x] |
| 6 | the trust seam, owner = the named app account | the server process is not the chosen pid (a squatter) | refused | `AttachEndpointTests.Trust_decision` (row) | [x] |
| 7 | Linux, the client expects the peer to be another uid (`TrustedUserId` seam) and `--app-account` names an account whose uid the peer has | `-r "Note(a)"` | runs, 0; the same without `--app-account` gives 70 "... is not owned by that process; nothing was sent." (unchanged) | `AttachSecurityTests.Socket_of_the_app_account_is_trusted` (`[Platform("Linux")]`) | [x] |
| 8 | any app | `-r A() --app-account` (end), `-r A() --app-account --pid 3` | 64, one message "--app-account takes an account name: -r \"Command(...)\" --app-account <name>.", nothing sent | `AttachClientTests.Misused_switches_give_64` (rows) | [x] |
| 9 | any app | `-r A() --app-account=alice` | 64, "--app-account takes its value after a space: write '--app-account alice', not '--app-account=alice'." | `AttachClientTests.Switch_with_equals_gives_64` (row) | [x] |
| 10 | an app run without `-r` | `--app-account alice` alone, or `-p "Note(x)" --app-account alice` | 64, "--app-account works only with -r: -r \"Command(...)\" --app-account <name>.", `OnStart` never runs | `ProcessRunTests.App_account_without_r_gives_64` | [x] |
| 11 | an app with its own `--name value` arguments | `WithoutOwnArguments` / `CreateBuilder` get `--app-account alice` or `--app-account=alice` | both left out with their value; the app's arguments are kept | `CommandLineConfigurationTests.Without_own_arguments_strips_running_switches` (extended), `..._drops_equals_forms_of_own_switches_only` (row) | [x] |
| 12 | no account named `nobody-r11-xyz` | `-r A() --app-account nobody-r11-xyz` | 64, "Unknown account 'nobody-r11-xyz' given to --app-account.", nothing connected; with the name set through `AttachOptions.AppAccount` instead, the same 64 naming `AttachOptions.AppAccount` (see Notes) | `AttachClientTests.Unknown_app_account_gives_64` | [x] |
| 13 | Linux, `--app-account` names an account whose `/tmp/commandeer-<uid>/` exists but cannot be opened (an internal folder seam pointing at a 0000 folder of the test's own), and no instance of the app in the own folder | `-r "Note(a)" --app-account <name>` | 70, "No running <app> found for this user or for <name> (cannot open /tmp/commandeer-<uid>: permission denied)." | `AttachClientTests.Unreadable_app_account_folder_gives_70` (`[Platform("Linux")]`) | [x] |
| 14 | WSL account `commandeer-app` with the sudo rule (D35); the built `Commandeer.Asp.TestHost` started as it with `sudo -n -u commandeer-app` and `OperatorsGroup = commandeer-ops` (its socket in `/tmp/commandeer-<its uid>/`, 0750) | the test user runs `-r "Count()" --pid <its pid>` with and without `--app-account commandeer-app` | with it: the reply's value is 1 and 0; without it: 70 and "No Commandeer.Asp.TestHost with pid <pid> accepts -r." (see Notes), nothing sent. Inconclusive (`Assume.That`, "needs the commandeer-app account and sudo rule (design D35)") where `sudo -n -u commandeer-app true` does not exit 0 | `TestHostProcessTests.App_account_reaches_an_app_under_another_account` (`[Platform("Linux")]`) | [x] |
| 15 | an IIS app pool with `OperatorsGroup` and a shell of a member | `app -r "Cities()" --app-account "IIS AppPool\<pool>"` | the reply comes back | by hand (owner), open manual check | [ ] |

## Approach

1. `Commandeer.Console/Core/CommandeerSwitches.cs`: add `AppAccount = "--app-account"` to the switches with a value
   (`WithValue`, so `EqualsMisuse` covers it) and to `RemoveFrom`'s always-takes-the-next-argument list; update the
   doc comments that list the switches.
2. `Commandeer.Cmd/ClientArguments.cs`: read `--app-account <name>` into a new `AppAccount` property (null when
   absent); a missing value or one starting with `-` is the misuse of row 8, found left to right. Update `Misused`.
3. `Commandeer.Cmd/ProcessArguments.cs`: `--app-account` without `-r` is a misuse (row 10), checked after
   `--timeout`'s; it takes its value like `--pid`.
4. `Commandeer.Cmd/AttachOptions.cs`: public `string? AppAccount { get; set; }` with XML docs (set only in code,
   through `TryRunClientAsync(args, o => o.AppAccount = ...)`; the switch wins; null trusts only the own account).
   Rewrite `OperatorsGroup`'s doc, which says members need a client of their own.
5. `Commandeer.Cmd/Attach/UnixAccounts.cs`: `UserId(string name)` through `getpwnam_r` (null when unknown), next to
   the existing `GroupId(string)`.
6. `Commandeer.Cmd/Attach/AttachEndpoint.cs`:
   - an internal trusted-account value resolved once per run (`AttachAccount` or a small record: Windows the
     `SecurityIdentifier` from `NTAccount.Translate`, Linux the uid and the name); an unknown name is reported by
     the caller as row 12.
   - split `IsTrusted` into the platform read (server pid and owner of the connected stream) and a pure decision
     (`IsTrusted(serverPid, owner, chosenPid, own, appAccount)`) that rows 3–6 test on every job; owners are
     compared as SID values or uids.
   - Linux `Instances(appName, appAccount)`: the own folder as today plus `/tmp/commandeer-<account uid>/` (an
     internal seam for that folder, like `TrustedUserId`, for row 13), each instance remembering its socket path so
     `ConnectAsync` connects to the path it was found at; an existing account folder that cannot be listed is
     reported back (reason: "permission denied" for `UnauthorizedAccessException`, else the exception's message).
   - `ConnectAsync` takes the app account and passes it to the trust check.
7. `Commandeer.Cmd/Attach/AttachClient.cs` and `AttachPrompt.cs`: carry the app account through `OpenAsync`,
   `TryConnectAsync` (the prompt's reconnect) and the "not listening" message of row 13.
8. `Commandeer.Cmd/CommandeerAttach.cs`: resolve the account (switch over option) after the misuse check and before
   anything is listed; unknown name → 64 (row 12). Update the `TryRunClientAsync` and `WithoutOwnArguments` docs.
9. `Commandeer.Asp.TestHost/Program.cs`: `AddAttach(o => o.OperatorsGroup = Environment.GetEnvironmentVariable(
   "COMMANDEER_TEST_OPERATORS_GROUP"))` (null when unset, so R4's test is unchanged).
   `Commandeer.Asp.Tests/TestHostProcessTests.cs`: row 14. Start `sudo -n -u commandeer-app env
   COMMANDEER_TEST_OPERATORS_GROUP=commandeer-ops <dotnet host> <folder>/Commandeer.Asp.TestHost.dll` (the dotnet
   host's full path, since `commandeer-app`'s PATH has no `dotnet`), find the app's pid from the new socket file
   in `/tmp/commandeer-<uid of commandeer-app>/`, run the client in-process (`CommandeerAttach.RunClientAsync`,
   visible to `Commandeer.Asp.Tests`), and stop the app with `sudo -n -u commandeer-app kill <pid>` in a `finally`
   (SIGKILL on `sudo` would not reach it).
10. Tests of rows 1–13 in `Commandeer.Cmd.Tests` (`AttachClientTests`, `AttachEndpointTests`, `AttachSecurityTests`,
    `ProcessRunTests`, `CommandLineConfigurationTests`).

Nothing is deleted.

## Docs

- `docs/user-guide/attach.md`: the operators-group section says `-r --app-account <account>` (and
  `AttachOptions.AppAccount`) instead of "a client of their own"; the switch list gets `--app-account`.
- `docs/user-guide/security.md`: the operators row and the checklist line about the `-r` client.
- `docs/user-guide/hosting.md` and `runs-and-scripts.md`: the switch lists if they enumerate `-r`'s switches.
- `Commandeer.Console/README.md`: the operators-group lines and the switch list.
- `docs/commandeer-framework-design.md`: D30's "until a `-r` that trusts a named app account is decided" becomes
  what R11 did; the decision log row for R11 if the slice decides anything new (Notes below).
- `docs/commandeer-aspnet.md`: point 2 says R11 is in; the manual check stays the owner's.

## Manual check

- `dotnet build`, `dotnet test`, `pwsh scripts/night/nightctl.ps1 gate -Linux` (row 14 must pass there, not be
  inconclusive).
- The smoke script (plan section 8) is unchanged: the booking sample does not use `--app-account`.
- From the booking sample with attach on: `dotnet run -- -r "Search(...)" --app-account <own account>` reaches it;
  `-r "X()" --app-account nobody-r11-xyz` prints the unknown-account message and exits 64.

## Notes

- Decided overnight: the real cross-account test reuses the built `Commandeer.Asp.TestHost` (it maps `Count()`
  without a check) and lives in `Commandeer.Asp.Tests`, because D35 speaks of "the built test app" with one query
  mapped without a check, which is that host; its `OperatorsGroup` comes from an environment variable read in the
  test host's own `Program.cs`, so no new project is added.
- Decided overnight: when the unknown name comes from `AttachOptions.AppAccount` (no switch), the message reads
  "Unknown account '<name>' given to AttachOptions.AppAccount." with 64, because D35's message names where the
  name was given and the switch is not there to name; with the switch, D35's message as written.
- Decided overnight: a `/tmp/commandeer-<uid>/` of the app account that does not exist is "nothing there" (the
  usual "No running <app> accepts -r." and 70), and only one that exists but cannot be listed gives D35's
  "cannot open" message, because the client already treats its own missing folder that way (R2) and D35 ties the
  message to a folder that "cannot be opened".
- Decided overnight: on Windows the client lists instances as today (pipes whose ACL admits this user); only the
  owner check widens, because D35 names only the SID comparison for Windows.
- Decided overnight: in row 14 the client without `--app-account` gives "No Commandeer.Asp.TestHost with pid <pid>
  accepts -r." and 70, not the untrusted-pipe message the row first named, because D35 has the Linux client list
  `/tmp/commandeer-<uid>/` of the app account only when that account is given: without it the app's socket is never
  found, so nothing is connected and nothing is sent (the refusal D35 asks for). The untrusted message for a socket that
  is found but owned by another account is row 7's.
- Decided overnight: on Linux the client connects to the socket in its own folder when that file exists, else to the one
  in the app account's folder (`AttachEndpoint.SocketPathOf`), instead of carrying the path found by the listing,
  because the pid names one process, so both lookups find the same file and the prompt's reconnect needs no extra state.
- Decided overnight: row 15's command is written `app -r "Cities()" --app-account "IIS AppPool\<pool>"`, because `-r`
  takes its line from the next argument (D26, D27): `app -r --app-account ... "Cities()"` opens the prompt and
  leaves `Cities()` to the app's own arguments. commandeer-aspnet.md point 2 is written the same way.
- Open manual check (overnight): an IIS pool with `OperatorsGroup` driven with
  `app -r "Cities()" --app-account "IIS AppPool\<pool>"` from a shell of a member (D35, commandeer-aspnet.md point 2).
- Review (overnight): rows 1-14 each have a test that exercises the path the slice describes, and none was bent to pass
  (row 7 trusts the app account, not the own one; row 2's option does not resolve, so the switch must win; row 12
  checks the switch and the option). Reading the uid at offset `2 * IntPtr.Size` in `UnixAccounts.UserId` matches
  glibc's `struct passwd`. The change follows the slice, touches nothing out of scope, and the docs listed are updated.
- Verified at close: `nightctl gate -Linux` ran row 14 (`App_account_reaches_an_app_under_another_account`) and it
  passed there (Linux `Commandeer.Asp.Tests`: 45 passed, 0 skipped), not inconclusive.
- Review leftovers filed as F21: on Windows `ResolveAccount` also accepts group names (`--app-account Administrators`),
  while D35 says one named account (not blocking: the pid check holds); an empty or white-space `AppAccount` gives
  "Unknown account '' given to ..." and 64, untested and undocumented; Linux `SocketPathOf` prefers a stale own-folder
  socket with a reused pid over the live app-account one; the guide does not say that an app under `XDG_RUNTIME_DIR`
  (a systemd user) is never found by `-r --app-account`; `ResolveAccount`'s catch filter is any `SystemException`;
  row 14's test fails unclearly on a leftover 0700 folder and can leave the host running when it never listened;
  row 13's test fails under a root runner. Also filed there: F20's `Unknown_policy_fails_p_run_and_start` warns CS1998
  in a full build.
- Close (overnight): design D32 and the "Pipe identity (default)" row no longer say that operators need a client of
  their own; they name `--app-account` / `AttachOptions.AppAccount` (D35).
