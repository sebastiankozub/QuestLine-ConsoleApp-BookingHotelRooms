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

## Renames: sed rewrites line endings, and Visual Studio brings old folders back

`sed -i` in Git Bash writes LF, so with `core.autocrlf=true` every file it touched shows as modified even
where nothing changed; staging clears the noise, `git checkout` does not. Rename with a script that keeps
the bytes it does not change (Python with `newline=''`). An open Visual Studio recreates `bin`/`obj` of the
old project folders after a `git mv`: check they hold only build output, then delete them.

## Python edits on Windows: always pass `encoding='utf-8'`

Python here reads and writes cp1252 by default. A doc with `│` or `▼` then fails on write, and `open(p, 'w')`
has already emptied the file (H2a lost `docs/user-guide/README.md` that way; `git checkout` restored it).
Pass `encoding='utf-8'` (or set `PYTHONUTF8=1`), and write bytes only after every replacement succeeded.
Also compute slice indices after any replacement that changes the text's length.

## `dotnet sln add` into a solution folder fails for the second project

Adding two projects to `samples` (`--solution-folder samples`), in one call or two, adds the first and then
refuses the second ("already contains a project with the filename …"), writing nothing for it. Add the
second with `--in-root` and move it under the folder by adding its line to `NestedProjects`; check with
`dotnet sln list`.

## Unicode escapes in edits: check the bytes

In F8 the edit tool wrote the text `\uFFFD` as the character itself, in a raw C# string (the test failed
on length) and in an XML doc. Test output on the console then looked right, which hid it. When an escape
must stay text, write it with a script and check with `git grep -n $'\xef\xbf\xbd'`.
