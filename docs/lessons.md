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

A review fix in H1 added a catch to the session that the dispatcher already did (so it was never run and
used a different message rule), and let every `OperationCanceledException` through. A handler's own
timeout throws one too (`HttpClient`), so that turned faults into "cancelled". Before guarding, check what
the callee already catches and how it builds the message. Filter cancellation on the caller's token:
`when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))`.

## Python edits on Windows: always pass `encoding='utf-8'`

Python here defaults to cp1252: a doc with `│` fails on write after `open(p, 'w')` has emptied it (H2a lost a
page that way). Pass `encoding='utf-8'`, write only after every replacement succeeded, and keep the file's
line endings (`newline=''`, replacement text in `\r\n` when the file has them; `sed -i` writes LF).

## `dotnet sln add` into a solution folder fails for the second project

Add it with `--in-root`, then move it with a `NestedProjects` line; check with `dotnet sln list`.

## Unicode escapes in edits: check the bytes

In F8 the edit tool wrote `\uFFFD` as the character itself, and console output hid it. When an escape must
stay text, write it with a script and check with `git grep -n $'\xef\xbf\xbd'`.

## Screenshots wash out pale chart colours

In D2 the computer-use screenshot of the WinForms chart showed no grey cloud area and SteelBlue as cyan, and
a correct chart looked broken. Before changing plot code, capture the window with .NET
(`Graphics.CopyFromScreen` after `SetProcessDPIAware`) and look at that.

## Windows pipes: read before impersonating, read while writing

In R8 `RunAsClient` (`ImpersonateNamedPipeClient`) failed on a fresh connection: the server must read
from the pipe first, so the caller is read with the first request. A Windows pipe has no buffer, so a client
writing a long request blocks while the server writes its refusal: start reading the reply before writing.

## Pipe names are machine-wide: tests that connect pass `--pid`

An app with attach on and no `AppName` listens as `testhost` in a test, like every other test host on the
machine, and overlapping runs (night gates) can each have one. F13's flaky default-name test gave 64 ("2
instances") when reproduced; the R3 gate's 70 was not seen again and is only most likely the same collision.
A test that connects by a shared name passes `--pid` of its own process.

## .NET deletes a Unix socket's file on dispose

On Linux, disposing the `Socket` that bound a path removes the file, so "bind, then close" never makes a stale
socket (R2's test passed on Windows only, since it never ran on Linux). Bind under another name and move the
file into place. Run `nightctl gate -Linux` (WSL) before trusting a `[Platform("Linux")]` test.
