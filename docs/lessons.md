# Lessons

Short notes on things that cost real time and can happen again. Keep under ~3 KB.

## Test assemblies are scanned as apps

`CommandeerAppTests` runs `RunAsync` on the `Commandeer.Console.Tests` assembly, so every **public** request
type in any test class becomes a command there. A new startup check (F1: handlers) makes unrelated test
types fail the app tests. Keep request types private unless an app test needs them as commands, and give
those a handler (or a factory registration in the `Run` helper).

## A running sample locks the build

A `ConsoleBookingApp` left open locks its `bin`, and the build fails with MSB3026/MSB3027. Close it, or build
and test with `--artifacts-path <scratch folder>`.

## Read the layer below before adding a guard

H1 added a catch the dispatcher already had, and let every `OperationCanceledException` through, so a
handler's own timeout (`HttpClient`) became "cancelled". Check what the callee already catches, and filter
cancellation on the caller's token: `when (!(ex is OperationCanceledException && token.IsCancellationRequested))`.

## Python edits on Windows: always pass `encoding='utf-8'`

Python here defaults to cp1252: a doc with `│` fails on write after `open(p, 'w')` has emptied it (H2a lost a
page that way). Pass `encoding='utf-8'`, write only after every replacement succeeded, and keep the file's
line endings (`newline=''`, replacement text in `\r\n` when the file has them; `sed -i` writes LF). An escape
that must stay text (`\uFFFD`, F8) is written by a script and checked with `git grep -n $'\xef\xbf\xbd'`.

## `dotnet sln add` into a solution folder fails for the second project

Add it with `--in-root`, then move it with a `NestedProjects` line; check with `dotnet sln list`.

## Windows pipes: read before impersonating, read while writing

In R8 `RunAsClient` (`ImpersonateNamedPipeClient`) failed on a fresh connection: the server must read
from the pipe first, so the caller is read with the first request. A Windows pipe has no buffer, so a client
writing a long request blocks while the server writes its refusal: start reading the reply before writing.

## Pipe names are machine-wide: tests that connect pass `--pid`

An app with attach on and no `AppName` listens as `testhost`, like every other test host on the machine, and
overlapping runs (night gates) can each have one: F13's flaky test gave 64 ("2 instances"). A test that connects
by a shared name passes `--pid` of its own process.

## .NET deletes a Unix socket's file on dispose

On Linux, disposing the `Socket` that bound a path removes the file, so "bind, then close" never makes a stale
socket (R2's test passed on Windows only, since it never ran on Linux). Bind under another name and move the
file into place. Run `nightctl gate -Linux` (WSL) before trusting a `[Platform("Linux")]` test.

## A cancelled `SemaphoreSlim.WaitAsync` can still get the semaphore

`WaitAsync(token)` drops a cancelled waiter only after a hop to the pool, so a `Release()` in between hands it
the semaphore and its line runs (R9's gate, a WSL-only flake in `CommandSessionTests`). After taking a gate,
check the tokens again inside the `try` that releases it.

## Listing `\\.\pipe\` can skip a pipe

Windows lists the pipe folder in pieces, so a listing taken while other pipes come and go can miss one that exists
(F22: `-r` gave 70 "No running ..." under load, behind two flaky tests). Look a known pipe up by name
(`AttachEndpoint.PipeExists`). Before guessing at a flake, make the test print the client's exit code and stderr.
