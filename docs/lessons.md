# Lessons

Short notes on things that cost real time and can happen again. Keep under ~3 KB.

## Test assemblies are scanned as apps

`CommandeerAppTests` runs `RunAsync` on the `Commandeer.Console.Tests` assembly, so every **public** request
type in any test class becomes a command there. A new startup check (F1: handlers) makes unrelated test
types fail the app tests. Keep request types private unless an app test needs them as commands, and give
those a handler (or a factory registration in the `Run` helper).

## A running sample locks the build

A `ConsoleBookingApp` left open (often in a terminal tab) locks `ConsoleBookingApp/bin`, and the build
retries for a while, then fails with MSB3026/MSB3027. Close the app first. If it cannot be closed, build
and test with `--artifacts-path <scratch folder>` and run the exe from there.

## Read the layer below before adding a guard

A review fix in H1 added a catch to the session that the dispatcher already did (so it was never run and
used a different message rule), and let every `OperationCanceledException` through. A handler's own
timeout throws one too (`HttpClient`), so that turned faults into "cancelled". Before guarding, check what
the callee already catches and how it builds the message. Filter cancellation on the caller's token:
`when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))`.

## Python edits on Windows: always pass `encoding='utf-8'`

Python here reads and writes cp1252 by default. A doc with `│` or `▼` then fails on write, and `open(p, 'w')`
has already emptied the file (H2a lost `docs/user-guide/README.md` that way; `git checkout` restored it).
Pass `encoding='utf-8'` (or set `PYTHONUTF8=1`) and write only after every replacement succeeded. Keep the
file's line endings (`sed -i` in Git Bash writes LF too): convert the replacement text to `\r\n` when the file has them.

## `dotnet sln add` into a solution folder fails for the second project

The second project into the same folder is refused ("already contains a project …"). Add it with
`--in-root`, move it with a `NestedProjects` line and check with `dotnet sln list`.

## Unicode escapes in edits: check the bytes

In F8 the edit tool wrote the text `\uFFFD` as the character itself, in a raw C# string (the test failed
on length) and in an XML doc. Test output on the console then looked right, which hid it. When an escape
must stay text, write it with a script and check with `git grep -n $'\xef\xbf\xbd'`.

## Screenshots wash out pale chart colours

In D2 the computer-use screenshot of the WinForms chart showed no grey cloud area and SteelBlue as cyan, and
a correct chart looked broken. Before changing plot code, capture the window with .NET
(`Graphics.CopyFromScreen` after `SetProcessDPIAware`) and look at that.

## Windows pipes: read before impersonating, read while writing

In R8 `RunAsClient` (`ImpersonateNamedPipeClient`) failed on a fresh connection: the server must read
from the pipe first, so the caller is read with the first request. A Windows pipe has no buffer, so a client
writing a long request blocks while the server writes its refusal: start reading the reply before writing.
