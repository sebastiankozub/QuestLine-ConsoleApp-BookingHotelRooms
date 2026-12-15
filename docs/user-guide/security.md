# Security of attach

Attach ([Attaching from another window](attach.md)) lets lines from another process run inside your running app.
This page is for the person who reviews that: what it protects, where the trust boundary is, what is on by
default, which guarantees hold (each is a test), and what to check before production.

**In one sentence:** attach is an API like your REST API, secured the same way (requests mapped one by one, each
with its own check, everything else absent), but reachable only from the same machine or container.

It is an operations console, next to tools security teams already accept: the Rails console and Django's
`manage.py` (operating an app through its own code), `dotnet-counters` and `dotnet-dump` (a local diagnostics
pipe into a running .NET process), and `kubectl exec` (access the platform already controls). It grants no
access of its own: people who can already reach the machine get a typed, validated and audited way to act
instead of raw SQL or edited files.

## Scope

This page is about lines that come through the attach pipe (`-r`). The prompt, a session hosted in your own app
and `-p` runs are your own process: they grant nothing a shell on that machine does not already have, and who
may start them is decided by the machine or the pipeline, not by Commandeer.

Only Windows and Linux are targets. On other systems, such as macOS, every caller is anonymous (so every remote
line is refused) and the `-r` client trusts no socket.

## Threat model

| Who | Can they reach the app? |
|---|---|
| Someone on another machine | No. There is no network listener. On Windows the pipe's ACL denies NETWORK (S-1-5-2), so even SMB access to `\\host\pipe\...` is refused; on Linux it is a Unix socket, which has no network side. |
| Another user on the same machine | No, unless you admit their group (`OperatorsGroup`). Windows: the pipe's ACL admits only the app's account. Linux: the socket's folder is 0700 and the socket 0600 (a folder that exists already keeps its mode, so a folder you loosened yourself, such as 0777, stays that way and is yours to fix; the socket is always 0600). |
| A member of the operators group | The pipe admits them (Windows ACL; Linux socket group). The framework's `-r` client trusts only a pipe its own account owns, so they name the app's account: `app -r "Line()" --app-account <account>` (or `AttachOptions.AppAccount`). The client then also trusts a pipe owned by that one account, never a group (on Windows a group such as `Administrators` is refused with 64), still only when its server process is the instance chosen (see [Attaching from another window](attach.md)); on Linux the socket must also be in a folder the group can traverse (`/tmp/commandeer-<uid>/`): `--app-account` lists only that folder, so an app whose socket is under `XDG_RUNTIME_DIR` (`/run/user/<uid>/commandeer/`, a systemd user service) is never found. Every line is still identified as that person and must pass the mapping's checks (`Require(...)`), which run for each line; map with `AttachChecks.SameUser` and they are refused. |
| Another user who creates a pipe by your app's name first, hoping your `-r` sends it your lines | No. The `-r` client checks that the pipe belongs to the process it chose and to your account (or the one account named with `--app-account`) before it sends anything (exit 70, "nothing was sent"). The server refuses to join a pipe that exists already. |
| The app's own account | Yes, and it is identified as such. That account can already run anything with the app's rights; attach gives it a typed and audited way to do it. |
| A client that sends huge or endless requests, or opens connections and says nothing | Bounded: `MaxLineLength` (64 KiB; at most 16 MiB, buffered only as bytes arrive), `LineTimeout` (10 s), `IdleTimeout` (10 min). The connection closes; the attempt is audited. |

Out of scope: an attacker who already runs code as the app's account or as an administrator (they can attach a
debugger as well), and the handlers themselves: a mapped request does what its handler does, so map what you
would expose in a REST API, and validate as you would there.

## Trust boundary

```
 another process ──► pipe / socket ──► caller read from the pipe ──► checks ──► the app's session ──► handler
                    (ACL, file modes)   (WindowsIdentity, SO_PEERCRED)  (mapping, Require)  (validators)
```

* **The boundary is the pipe.** Who may connect is decided by the operating system (the ACL or file modes);
  who the caller is comes from the pipe itself, never from the request. Nothing typed can claim another identity.
* **Inside, it is your app.** A line that passes runs through the same session, validators, DI scope and outputs
  as a typed line. Only deployed code runs: there is no code loading or evaluation of any kind.
* **The format is narrow.** One JSON line `{"line":"..."}` in, one JSON line out. Anything else is refused.

## Defaults

| What | Default |
|---|---|
| Attach | off; only code turns it on (`EnableAttach`), configuration can only switch it off |
| Reachable requests | none until mapped (`MapAttach<T>()`, `MapAttachQueries()`, `MapAttachAll()`); `Help()` and `Exit()` always |
| Checks | none beyond "an identified caller who could open the pipe": add `Require(...)`, or in a generic host `RequireAuthorization("Policy")` |
| Who can open the pipe | the app's own account only; NETWORK denied |
| Operators group | none |
| Anonymous callers | refused (`Forbidden`) |
| Limits | 64 KiB per request (at most 16 MiB), 10 s per request until it runs, 10 min idle |
| Tokens | refused until signed-in callers are supported |
| Audit | every attempt, refused ones included, through the app's `ILogger` (category `Commandeer.Attach`) |

## Guarantees and their tests

Each guarantee is a test in `Commandeer.Cmd.Tests`, the policy rows in `Commandeer.Asp.Tests` (Windows and Linux
tests run in CI on both systems).

| Guarantee | Test |
|---|---|
| Attach is off until the app's code turns it on | `AttachTests.Attach_is_off_by_default` |
| Configuration can switch attach off, never widen it (no mapping, limit or group from configuration) | `AttachSecurityTests.Configuration_cannot_widen_attach` |
| Nothing is reachable until it is mapped; an unmapped request is refused like an unknown command | `AttachTests.Unmapped_request_is_refused` |
| Every caller is identified; an anonymous caller is refused | `AttachSecurityTests.Anonymous_caller_is_refused` |
| A caller failing a mapping's check is refused; every check that applies must pass; checks run for each line, for that line's request only | `AttachSecurityTests.Caller_failing_the_check_is_refused`, `Every_check_that_applies_must_pass`, `Check_runs_for_each_line`, `MapAttachAll_check_runs_only_for_the_lines_type` |
| A generic host's mapping with `RequireAuthorization(...)` refuses a caller who fails one of the app's named policies, or whose policy throws, with `Forbidden`, audited `Refused`; every policy and `Require(...)` check must pass; the same policy gives the same verdict to the app's own code; `Help()` lists only what the caller passes | `HostAuthorizationTests.Policy_that_passes_lets_the_line_run`, `Policy_that_fails_refuses_with_forbidden`, `Policy_that_throws_refuses`, `Every_policy_and_check_must_pass`, `Same_policy_guards_app_code_and_attach`, `Help_lists_only_what_the_caller_passes` |
| A policy name nobody registered stops the app before any line runs or the pipe listens | `HostAuthorizationTests.Unknown_policy_fails_p_run_and_start`, `Unknown_policy_names_its_mapping` |
| `AttachChecks.SameUser` admits only the app's account | `AttachSecurityTests.SameUser_admits_only_the_apps_account` |
| Handlers see the caller | `AttachSecurityTests.Handler_sees_the_caller`, `Windows_caller_has_its_groups_as_roles`, `Linux_caller_has_its_groups_as_roles` |
| Every attempt is audited, refused ones included, with caller, line, request type, outcome and duration | `AttachSecurityTests.Refused_attempt_is_audited`, `AttachTests.Every_remote_line_is_audited`, `AttachSecurityTests.Line_ended_by_closing_session_is_audited` |
| Requests have a size limit (1 byte to 16 MiB, checked at startup) and a timeout, also for a line waiting behind one an embedded app runs; idle connections close | `AttachSecurityTests.Oversized_line_is_refused`, `MaxLineLength_out_of_range_fails_at_startup`, `Long_line_within_a_large_limit_is_read`, `AttachLineReaderTests.Buffer_grows_as_bytes_arrive`, `AttachSecurityTests.Line_timeout_closes_the_connection`, `Embedded_line_waiting_for_the_session_times_out`, `Idle_connection_is_closed` |
| A token is refused until it can be checked | `AttachSecurityTests.Token_field_is_refused` |
| Local only: the Windows pipe denies NETWORK and admits only the app's account; a later Linux app never tightens the shared socket folder | `AttachEndpointTests.Pipe_denies_network`, `AttachEndpointTests.Linux_socket_is_private_to_the_user`, `Later_app_leaves_the_folders_mode_alone` |
| An operators group is admitted by the pipe (ACL, socket group and modes) only when named, and an unknown one stops the app | `AttachSecurityTests.Operators_group_is_admitted_on_Windows`, `Operators_group_is_admitted_on_Linux`, `Unknown_operators_group_fails_at_startup` |
| The client sends nothing to a pipe it does not trust | `AttachSecurityTests.Client_refuses_a_pipe_it_does_not_trust`, `Client_refuses_a_socket_it_does_not_trust`, `Client_refuses_a_socket_of_another_user` |
| `--app-account` widens the client's trust to that one account only: a squatter's pipe and a third account's are still refused, an unknown name or a group stops the client with 64, and an app under another account is reached | `AttachEndpointTests.Trust_decision`, `AttachEndpointTests.App_account_kind`, `AttachSecurityTests.Socket_of_the_app_account_is_trusted`, `AttachClientTests.Unknown_app_account_gives_64`, `AttachClientTests.Group_app_account_gives_64` (Windows), `TestHostProcessTests.App_account_reaches_an_app_under_another_account` (Linux) |
| A remote caller's Windows identity is released with its connection, and not before a line still running on it ends | `AttachSecurityTests.Caller_identity_is_disposed_with_its_connection`, `AttachSecurityTests.Caller_identity_outlives_a_line_running_at_stop` |
| A persistent fault of the pipe does not spin | `AttachSecurityTests.Persistent_listener_fault_backs_off` |

## Production checklist

* [ ] **Map only what you would expose as an API.** Prefer `MapAttach<T>()` one by one; use
      `MapAttachQueries()` or `MapAttachAll()` only where every request is meant to be reachable.
* [ ] **Give every mapping a check.** `Require(AttachChecks.SameUser)` for the app's own account, or a role
      (`Require(c => c.IsInRole(@"CONTOSO\ops"))`) for an operators group.
* [ ] **Admit a group only when people need it** (`OperatorsGroup`), and check that group's membership like any
      other privileged group. Its members run `-r` with `--app-account <the app's account>` when the app runs
      under another account: without it the `-r` client refuses a pipe its own account does not own. On Linux,
      put the socket where the group can traverse and `--app-account` looks: run the app without `XDG_RUNTIME_DIR`
      (a systemd user service has it set), so the socket is in `/tmp/commandeer-<uid>/`.
* [ ] **Collect the audit.** Register an `ILoggerFactory` and route category `Commandeer.Attach` to your log
      store or SIEM; without one nothing is logged.
* [ ] **Keep the limits** unless a request really needs more (`MaxLineLength`, `LineTimeout`, `IdleTimeout`).
* [ ] **Know how to switch it off** without a deployment: `Commandeer:Attach:Enabled = false` in configuration.
* [ ] **Handlers validate as for a REST API:** a remote line is input from outside the process.
* [ ] **Run the app under its own account**, not a shared or administrator one: the pipe is that account's.

Next: [Attaching from another window](attach.md).
