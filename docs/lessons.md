# Lessons

Short notes on things that cost real time and can happen again. Keep under ~3 KB.

## Test assemblies are scanned as apps

`CommandeerAppTests` runs `RunAsync` on its own test assembly, so every **public** request type there becomes a
command, and a new startup check (F1) fails unrelated tests. Keep test requests private unless a test needs them
as commands, and give those a handler.

## A running sample locks the build

A `ConsoleBookingApp` left open locks its `bin` (MSB3026/MSB3027). Close it, or build with `--artifacts-path`.

## Read the layer below before adding a guard

H1 added a catch the dispatcher already had, and let every `OperationCanceledException` through, so a
handler's own timeout (`HttpClient`) became "cancelled". Check what the callee already catches, and filter
cancellation on the caller's token: `when (!(ex is OperationCanceledException && token.IsCancellationRequested))`.

## Python edits on Windows: always pass `encoding='utf-8'`

Python here defaults to cp1252: a doc with `│` fails on write after `open(p, 'w')` has emptied it (H2a lost a
page). Pass `encoding='utf-8'` and `newline=''`, write only after every replacement succeeded, and keep the
file's line endings (`sed -i` writes LF). Check that an escape such as `\uFFFD` stayed text (F8).

## `dotnet sln add` into a solution folder fails for the second project

Add it with `--in-root`, then move it with a `NestedProjects` line; check with `dotnet sln list`.

## Screenshots wash out pale chart colours

In D2 a computer-use screenshot showed a correct chart without its grey area. Before changing plot code,
capture the window with .NET (`Graphics.CopyFromScreen` after `SetProcessDPIAware`) and look at that.

## Windows pipes: read before impersonating, read while writing

`ImpersonateNamedPipeClient` fails until the server has read from the pipe (R8). A pipe has no buffer, so a
client writing a long request blocks while the server writes its refusal: start reading before writing.

## Pipe names are machine-wide: tests that connect pass `--pid`

An app with attach on and no `AppName` listens as `testhost`, like every test host on the machine, so
overlapping runs gave 64 ("2 instances", F13). A test that connects passes `--pid` of its own process.

## .NET deletes a Unix socket's file on dispose

On Linux, disposing the `Socket` that bound a path removes the file, so "bind, then close" never makes a stale
socket (R2). Bind under another name and move the file into place. Run `nightctl gate -Linux` (WSL) before
trusting a `[Platform("Linux")]` test.

## A cancelled `SemaphoreSlim.WaitAsync` can still get the semaphore

`WaitAsync(token)` drops a cancelled waiter only after a hop to the pool, so a `Release()` in between hands it
the semaphore (R9, a WSL-only flake). After taking a gate, check the tokens again inside the `try` that releases it.

## Listing `\\.\pipe\` can skip a pipe

Windows lists the pipe folder in pieces, so a listing taken while other pipes come and go can miss one (F22: `-r`
gave 70 under load). Look a known pipe up by name (`AttachEndpoint.PipeExists`). Before guessing at a flake, make
the test print the client's exit code and stderr.
