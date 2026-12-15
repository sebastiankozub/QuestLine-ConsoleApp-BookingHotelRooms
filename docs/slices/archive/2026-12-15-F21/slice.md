# F21 Cross-account review leftovers

Status: done
Plan row: | F21 Cross-account review leftovers | Findings from the R11 review (2026-12-15), in Cmd's `-r` client and
the tests. Windows: `AttachEndpoint.ResolveAccount` takes any name `NTAccount.Translate` resolves, groups included, so
`--app-account Administrators` is accepted and a pipe whose owner SID is that group (an elevated process can set it) is
trusted, while D35 says one named account: reject SIDs that are not users or well-known service accounts, with the
unknown-name message or one of its own. An empty or white-space `AttachOptions.AppAccount` (an option bound from empty
configuration) or `--app-account ""` gives "Unknown account '' given to ..." and 64, untested and undocumented: treat
it as no account (null) or document and test the 64. Linux: `AttachEndpoint.SocketPathOf` prefers the own-folder
socket whenever that file exists, so a stale own-folder file with the pid of a live app-account instance (pid reuse)
makes the connect fail with "not listening" although `Instances` found the live one: carry the path found by the
listing. The user guide does not say that an app whose socket is under `XDG_RUNTIME_DIR` (`/run/user/<uid>/commandeer/`,
a systemd user) is never found by `-r --app-account`, which lists only `/tmp/commandeer-<uid>/`: say so in attach.md
and security.md. `ResolveAccount`'s catch filter `IdentityNotMappedException or ArgumentException or SystemException`
is any `SystemException`: name only the exceptions meant. `TestHostProcessTests.App_account_reaches_an_app_under_another_account`
fails with `UnauthorizedAccessException` when `/tmp/commandeer-<uid of commandeer-app>/` is left 0700 from an earlier
run without the operators group (give a clear message or an inconclusive result), and when the host never listened its
`finally` kills only `sudo`, leaving the host running as `commandeer-app`. `AttachClientTests.Unreadable_app_account_folder_gives_70`
relies on a 0000 folder being unreadable, which is false under a root test runner: make it inconclusive there.
`HostAuthorizationTests.Unknown_policy_fails_p_run_and_start` (F20) is `async` with no `await`, so a full build of
`Commandeer.Asp.Tests` warns CS1998 (seen in the Linux gate; the Windows gate's incremental build did not recompile
it): make it synchronous. | S | R11 | tests: a group name given to `--app-account` on Windows is refused as decided;
an empty or white-space app account behaves as decided; a stale own-folder socket with the pid of a live app-account
instance does not hide it; the cross-account test gives a clear message or is inconclusive for a leftover 0700 folder
and stops the host when it never listened; the unreadable-folder test is inconclusive as root; a full build of the
tests has no warning; attach.md and security.md name the `XDG_RUNTIME_DIR` limit. |

## Goal

An operator who runs `-r --app-account` can trust that it widens the client's trust to exactly one user or service
account (never a group, never an empty name), reaches the live instance even when a stale socket of the same pid lies
in their own folder, and learns from the guide that a systemd user's `XDG_RUNTIME_DIR` socket is out of reach; the
cross-account tests give clear verdicts on any machine.

## Out of scope

- `AttachEndpoint.ResolveGroup` (`AttachOptions.OperatorsGroup`) has the same broad catch filter; the plan row names
  only `ResolveAccount`, so `ResolveGroup` is left as it is (a later review may file it).
- Listing `XDG_RUNTIME_DIR` of another account (`/run/user/<uid>/commandeer/`, 0700 by systemd, so it could not be
  listed anyway): the slice only documents the limit.
- Linux groups given to `--app-account`: `getpwnam_r` resolves only users already, nothing to change.
- The IIS pool check stays R11's open manual check for the owner.

## Segment and rules

Segment: attach (`Commandeer.Cmd`, the `-r` client), plus tests in `Commandeer.Cmd.Tests` and `Commandeer.Asp.Tests`
and the user guide.

- Design D30 (client trust) and D35 (R11: one named account, misuse and unknown names give 64 before anything is
  connected, D27/F16 misuse rules).
- The trust decision stays a pure seam tested on every job; OS-specific tests use `[Platform("Win")]` /
  `[Platform("Linux")]` (D33); tests that connect pass `--pid` or use their own `AppName` (lessons).
- A real-account test that cannot run is inconclusive (`Assume.That` / `Assert.Inconclusive`), never `[Ignore]`d.
- Every new internal member gets `///` docs; classes sealed; no new package (P/Invoke to `advapi32` as the file
  already does to `kernel32`).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a SID kind and a SID value | the account-kind seam decides | a user (`SidTypeUser`) is accepted; a well-known service account is accepted: LocalSystem `S-1-5-18`, LocalService `S-1-5-19`, NetworkService `S-1-5-20`, a service virtual account `S-1-5-80-...` and an IIS pool `S-1-5-82-...`; a group, alias (`S-1-5-32-544`), well-known group (`S-1-1-0` Everyone, `S-1-5-11`), domain, computer or any other kind is refused | `AttachEndpointTests.App_account_kind` (every job) | [x] |
| 2 | Windows | `-r "Note(a)" --pid <pid> --app-account Administrators` (and `BUILTIN\Users`) | stderr `'Administrators' given to --app-account is not a user or service account.`, exit 64, nothing listed or connected | `AttachClientTests.Group_app_account_gives_64` `[Platform("Win")]` | [x] |
| 3 | Windows | `AttachOptions.AppAccount = "BUILTIN\\Users"`, no switch | stderr `'BUILTIN\Users' given to AttachOptions.AppAccount is not a user or service account.`, exit 64 | `AttachClientTests.Group_app_account_gives_64` (second case) `[Platform("Win")]` | [x] |
| 4 | Windows, the app runs as the test user | `-r "Note(a)" --app-account "NT AUTHORITY\NETWORK SERVICE"` | the account resolves (a well-known service account is not refused as a group), the own-account pipe is still trusted and the line runs, exit 0 | `AttachClientTests.Service_app_account_is_accepted` `[Platform("Win")]` | [x] |
| 5 | any OS | `-r "Note(a)" --app-account ""` and `--app-account "  "` | misuse, the existing message `--app-account takes an account name: -r "Command(...)" --app-account <name>.`, exit 64, nothing connected | `ClientArgumentsTests` or `AttachClientTests.Blank_app_account_switch_gives_64` | [x] |
| 6 | an app listening for this user | `AttachOptions.AppAccount = ""` (and `"  "`), no switch | treated as no account: the line runs as without the option, exit 0, stderr empty | `AttachClientTests.Blank_app_account_option_is_no_account` | [x] |
| 7 | Linux; a live instance (this process) whose socket is in the app account's folder (`AccountFolder` replaced), and a stale, non-listening socket file of the same pid in the own folder | `-r "Note(a)" --pid <pid> --app-account <own user>` | the line runs through the app-account socket the listing found, exit 0 (no "No ... accepts -r.") | `AttachClientTests.Stale_own_socket_does_not_hide_the_app_account_instance` `[Platform("Linux")]` | [x] |
| 8 | Linux; `/tmp/commandeer-<uid of commandeer-app>/` exists and this user cannot list it (left 0700 by an earlier run) | the cross-account test runs | it is inconclusive with a message naming the folder and how to remove it, no `UnauthorizedAccessException` | `TestHostProcessTests.App_account_reaches_an_app_under_another_account` (by hand: `sudo -u commandeer-app chmod 0700` the folder, run, restore) | [x] |
| 9 | Linux; the host started through `sudo` never listens in time | the cross-account test's `finally` runs | the host process running as `commandeer-app` (a descendant of `sudo`) is killed through `sudo -n -u commandeer-app kill`, not only `sudo` | `TestHostProcessTests.App_account_reaches_an_app_under_another_account` (by hand: a short timeout or a wrong folder, then `pgrep -u commandeer-app` is empty) | [x] |
| 10 | Linux, the test runner is root (uid 0) or the 0000 folder can still be listed | `Unreadable_app_account_folder_gives_70` runs | inconclusive ("a 0000 folder is readable to root"), not failed | `AttachClientTests.Unreadable_app_account_folder_gives_70` (by hand under `sudo dotnet test --filter`, if available) | [x] |
| 11 | a full (non-incremental) build of `Commandeer.Asp.Tests` | `dotnet build --no-incremental` | no CS1998: `Unknown_policy_fails_p_run_and_start` is a synchronous `void` test with the same asserts | build output, `nightctl gate -Linux` | [x] |
| 12 | the user guide | a reader looks up `--app-account` on Linux | attach.md and security.md say that an app whose socket is under `XDG_RUNTIME_DIR` (`/run/user/<uid>/commandeer/`, a systemd user) is never found by `-r --app-account`, which lists only `/tmp/commandeer-<uid>/`, so such an app must run without `XDG_RUNTIME_DIR`; attach.md's exit-code table has the group message and the blank switch under 64 | by hand | [x] |

## Approach

1. `Commandeer.Cmd/Attach/AttachEndpoint.cs`, Windows account lookup: replace `NTAccount.Translate` in
   `ResolveAccount` with `LookupAccountNameW` (advapi32 P/Invoke, two-call buffer sizing), which gives the SID and its
   `SID_NAME_USE` in one call and fails with a return code, not an exception. A failed lookup is the unknown name
   (null, as today); the broad `catch (... or SystemException)` goes, so no exception filter is left there (only an
   `ArgumentException` for a malformed name, if the call path can still throw one). Add the pure seam
   `internal static bool IsAccountKind(int sidNameUse, string sid)` (example 1) and an internal `SID_NAME_USE`
   enum.
2. `ResolveAccount`'s result distinguishes "unknown" from "not a user or service account": e.g. an internal
   `AccountLookup` result or an `AttachAccount?` plus an `out bool isGroup`; `CommandeerAttach.RunClientAsync`
   writes `'<name>' given to <switch or option> is not a user or service account.` and 64 for the latter, the
   unknown message for the former.
3. Blank names: `ClientArguments` treats `--app-account` followed by an empty or white-space value as the "takes an
   account name" misuse; `CommandeerAttach` ignores a blank `AttachOptions.AppAccount` (null). `ResolveAccount`'s own
   blank check stays as a guard.
4. Linux path carry: the listing keeps each instance's socket path (e.g. `Instances(appName, appAccount, out
   unreadable)` backed by an internal list of `(ProcessId, Endpoint)`, with an internal overload or record
   `AttachInstance`); `AttachClient.OpenAsync` passes the found endpoint to the connect, the prompt keeps it for
   `ReconnectAsync` and its `Exists` check, and the busy check uses it. `SocketPathOf` is deleted. Public
   `Instances(string)`, `Exists(string, int)` and `ConnectAsync` overloads keep their signatures.
5. `Commandeer.Cmd.Tests`: examples 1–7 and 10 in `AttachEndpointTests` and `AttachClientTests` (example 7 binds the
   stale socket under another name and moves it into place, lessons "deletes a Unix socket's file on dispose").
6. `Commandeer.Asp.Tests/TestHostProcessTests.cs`: example 8 (catch `UnauthorizedAccessException` around the folder
   listing, `Assert.Inconclusive` with the folder and `sudo -n -u commandeer-app rm -r <folder>`), example 9 (when no
   pid was found, find the host among `sudo`'s descendants through `/proc/<pid>/task/*/children` or `/proc/*/stat`
   ppids and kill it as `commandeer-app`).
7. `Commandeer.Asp.Tests/HostAuthorizationTests.cs`: example 11.
8. Docs (below).

## Docs

- `docs/user-guide/attach.md`: the `XDG_RUNTIME_DIR` limit in the operators-group / `--app-account` section, the group
  refusal and the blank switch in the exit-code table, a blank `AttachOptions.AppAccount` meaning none.
- `docs/user-guide/security.md`: the `XDG_RUNTIME_DIR` limit in the operators-group row and checklist; the test table
  row for `--app-account` gains `AttachEndpointTests.App_account_kind` and `AttachClientTests.Group_app_account_gives_64`.
- `Commandeer.Cmd/AttachOptions.cs` `AppAccount` docs: one user or service account, a blank value is none.
- `docs/commandeer-framework-design.md` D35 (R11 part): a group or other non-account SID is refused with its own
  message and 64; a blank option is none and a blank switch is misuse; Windows resolves through `LookupAccountNameW`.
- `Commandeer.Console/README.md` and the plan tick at `slice-close`.

## Manual check

- `dotnet build`, `dotnet test`, `pwsh scripts/night/nightctl.ps1 gate -Linux` (the cross-account test must pass
  there, not be inconclusive; no CS1998 in the Linux build).
- The smoke script (plan section 8) is unchanged: the booking sample does not use `--app-account`.
- From the booking sample with attach on, on Windows: `-r "X()" --app-account Administrators` prints the group
  message and exits 64; `-r "X()" --app-account ""` prints the misuse and exits 64.
- Examples 8, 9 and 10 by hand in WSL where possible (they change the machine's folders or need root).

## Notes

- Decided overnight: a group (or any SID that is not a user or a well-known service account) given to
  `--app-account` gets its own message, `'<name>' given to --app-account is not a user or service account.` (or
  `given to AttachOptions.AppAccount`), and 64, because the plan row allows "the unknown-name message or one of its
  own" and the name does resolve, so "Unknown account" would mislead; 64 follows D35's rule for a bad name.
- Decided overnight: well-known service accounts are LocalSystem, LocalService, NetworkService, service virtual
  accounts (`S-1-5-80-*`) and IIS pool identities (`S-1-5-82-*`), because the plan row says "users or well-known
  service accounts" and D35 / R11 name IIS pools and Windows services as the targets; computer accounts are refused
  (a service under NetworkService owns its pipe as `S-1-5-20`, not as the computer).
- Decided overnight: `--app-account ""` or white-space is the existing "takes an account name" misuse (64), because
  D35 says a switch with no value is misuse under D27/F16; a blank `AttachOptions.AppAccount` is no account (null),
  because the plan row names it as an option bound from empty configuration, where empty means "not set".
- Decided overnight: `ResolveAccount` uses `LookupAccountNameW` instead of `NTAccount.Translate`, because it gives
  the SID kind the group check needs in the same call and reports failure by return code, which removes the
  `SystemException` filter the plan row asks to narrow.
- Decided overnight: `S-1-5-80-0` (NT SERVICE\ALL SERVICES, a group of every service) is refused although it starts
  with `S-1-5-80-`, because it is a group, not one service's account (D35: one named account).
- Example 4 (`Service_app_account_is_accepted`) passed before the change, as `NTAccount.Translate` accepted
  NetworkService already; it stays as the guard that the new kind check does not refuse a well-known service account.
- Example 7 was written before the path carry but only runs on Linux; on the old code `SocketPathOf` chose the
  own-folder stale file, so the connect failed with "No ... with pid ... accepts -r." (70). It passes in
  `nightctl gate -Linux`, as does the cross-account test (not inconclusive) and example 10 as a normal user.
- Example 8 checked by hand in WSL (2026-12-15): `/tmp/commandeer-999` set to 0700 through `sudo -n -u commandeer-app
  chmod`; the cross-account test was skipped as inconclusive with the folder and the removal hint; the mode was put
  back to 0750 and `pgrep -u commandeer-app` found nothing left running.
- The Windows checks from the booking sample were run: `--app-account Administrators` prints the group message and
  exits 64, `--app-account ''` prints the misuse and exits 64. The smoke script gives exit 2 as before.
- Open manual check (overnight): example 9, make the cross-account test's host never listen (a short `Timeout` or a
  wrong folder, by hand) and check that `pgrep -u commandeer-app` is empty after the test.
- Open manual check (overnight): example 10 as root (`sudo dotnet test --filter Unreadable_app_account_folder_gives_70`
  in WSL): the WSL account has no root sudo; it should be inconclusive there.
- Review (night run): examples 1-12 are each covered. Windows uses `LookupAccountNameW` with two-call sizing, a failed lookup returns null and the `SystemException` filter is gone; `IsAccountKind` accepts only `SidTypeUser` and well-known-group SIDs `S-1-5-18/19/20`, `S-1-5-80-*` (not `S-1-5-80-0`) and `S-1-5-82-*`; `CommandeerAttach` picks the group message or the unknown-name message through `notAnAccount`.
- Review: blank names are refused by `ClientArguments` through `IsNullOrWhiteSpace` before the `StartsWith('-')` check; a blank `AttachOptions.AppAccount` becomes null before it is resolved, and `ResolveAccount` keeps its own blank guard; both cases have tests.
- Review: on Linux `Find` returns an `AttachInstance` with the socket path `Listening` found (own-folder entries first, so `DistinctBy` keeps the own listening socket when both exist); the connect, the busy check and the prompt's reconnect use it, and `SocketPathOf` is deleted.
- Review: in `TestHostProcessTests` some of `sudo`'s descendants (its own root monitor with `use_pty`) cannot be killed as `commandeer-app`; those kills fail harmlessly.
- Review (nit, left as is): the `AttachAccount`-taking `ConnectAsync` overloads of `AttachConnection` and `AttachEndpoint` went from public to internal; their classes are internal, so the public API does not change.
- Review (nit, left as is): on Linux `Exists(AttachInstance)` is still `File.Exists` on the endpoint, so a prompt reconnect after a stale file reappears falls through to the connect, which then fails as not listening; behaviour unchanged.
- Review (nit, left as is): the reviewers disagreed on the punctuation of the new attach.md 64 row ('...`BUILTIN\Users`) Nothing is listed or connected.'); it matches the existing 'Unknown account' row, so it was not changed.
- Not filed: `AttachEndpoint.ResolveGroup` keeps its broad catch filter (out of scope here); a later review may file it.
