# Runs and scripts with `-p`

An app that ends `Main` with `RunOrProcessAsync` runs lines given on the command line in a new process and
exits with a code that says how they went, so a script or a CI job can use it. Without `-p` it opens the
prompt as before.

## Turn it on

Reference the `Commandeer.Cmd` project and end `Main` with one line:

```csharp
using Commandeer.Cmd;
using Commandeer.Console;

var app = CommandeerApp.CreateBuilder(args);
// ... services, outputs, OnStart as usual
return await app.RunOrProcessAsync();     // -p runs and exits; otherwise the prompt; returns the exit code
```

`RunOrProcessAsync` takes the same assemblies as `RunAsync`. `RunAsync` stays the prompt only.

## The forms

| Command line | Runs |
|---|---|
| `app` | the prompt, as `RunAsync` |
| `app -p "ListOrders(C42)"` | that line, then exits |
| `app -p "A()" -p "B()"` | the lines in order (`--process` is the long form) |
| `app -p --script orders.cmdr` | the lines of the file, in order |
| `app -p "A()" -p --script more.cmdr` | `A()`, then the file's lines |
| add `--continue` | every line, instead of stopping at the first failure |
| add `--output json` | the same lines, with one JSON line per line in place of the app's console text |

The app's own arguments stay where they are (`app --orders o.json -p "ListOrders(C42)"`), and
`app.RequiredArgument("orders")` reads them as before: Commandeer's switches (`-p`, `--process`, `-r`,
`--running`, `--script`, `--continue`, `--output`, `--pid`, `--timeout`, `--app-account`) and their values are left
out of them.

Give Commandeer's switches as separate arguments (`--script f.cmdr`). One of them written with `=` is misuse (64)
with a hint, before anything is built: `app --script=f.cmdr` gives "--script takes its value after a space: write
'--script f.cmdr', not '--script=f.cmdr'." and `--continue=yes` gives "--continue takes no value." (also for `-p=`,
`--output=`, `--pid=`, `--timeout=`, `--app-account=` and `-r=`, with `-r` see [Attaching from another
window](attach.md#from-the-terminal--r)). The app's own `--name=value` arguments are not Commandeer's and stay the
app's. An app that ends `Main` with `RunAsync` only checks none of this: there a switch written with `=`
(`--output=json`) is left out of the app's arguments without a word and the prompt opens. The `/script f.cmdr` form
is not recognised. The switches are found anywhere on the command line, so an app value must not be spelled like one
of them (`--title -p` takes `-p` as Commandeer's switch).

## Script files

Any extension works (the booking sample uses `.cmdr`). One line per command, as typed at the prompt.
Blank lines and lines starting with `#` (spaces before it allowed) are skipped. `Exit()` ends the whole run, not only
the script: the lines after it and any later `-p` items don't run (`app -p --script f.cmdr -p "B()"` does not run `B()`
when the file has `Exit()`), and the same holds for a `-p "Exit()"` line. The file is read whole while the switches are
checked, before anything is built and before the first line runs, so changing or deleting it during the run changes
nothing.

```
# orders.cmdr
ListOrders(C42)

CancelOrder(1001)
```

## Exit codes

| Code | When |
|---|---|
| 0 | every line succeeded (`Help()`, `Exit()` and blank lines count as success) |
| 1 | a line's handler or validator returned a failed result (`NotFound`, `Validation`, `Cancelled`, ...) |
| 2 | a line did not parse (unknown command, wrong arguments) |
| 70 | an unexpected failure, such as a handler that threw |
| 64 | Commandeer's switches were misused, or the app's startup arguments or settings are not valid (a `StartupException`, also from a validator of the record or of options bound with `Options<T>`); a message goes to stderr; for misused switches nothing is built (no services, no `OnStart`), for bad startup arguments or settings no line runs |
| 130 | Ctrl+C stopped the run (130 is the shells' code for SIGINT) |

Lines stop at the first failure and the run exits with its code. With `--continue` every line runs and the
run exits with the **first** failure's code; `Exit()` after a failed line keeps that code.

Ctrl+C stops the run even with `--continue`: the running line's token is cancelled, so a handler that honours it ends
with `Cancelled` "BookRoom was cancelled.", no further line runs, the outputs still get the exit outcome and the run
exits 130. A script can tell a run you stopped from one that failed (1). A handler that ignores its token cannot be
ended with Ctrl+C: later presses wait for it, so close the window or kill the process.

Misuse (64): one of Commandeer's switches written with `=` (above), `-p` without a line or `--script <file>` (a line
that starts with `-`, such as `-p "-Note(a)"`, counts as no line), `--script` without a file or not straight after a
`-p` (so `app -p "A()" --script f.cmdr` is misuse; write `-p --script f.cmdr` for each script), a script file that
doesn't exist, or that exists but cannot be read (`Cannot read script file <path>: <reason>.`), `--continue` without
`-p`, `--output` without `json` after it (another value such as `xml` or `JSON`, a switch, or nothing:
`app --output -p "A()"` is misuse) or without `-p`, `-p` together with `-r`, and `--pid`, `--timeout` or `--app-account`
without `-r`. These switch names are Commandeer's: an app cannot read its own `--pid <value>`, `--timeout <value>` or
`--app-account <value>` pair from the command line, since without `-r` it is misuse. `-r` drives the running app
instead, and `-r` alone opens a prompt there ([Attaching from another window](attach.md#from-the-terminal--r)); an app
without `if (await CommandeerAttach.TryRunClientAsync(args)) return;` first in `Main` exits 64 on `-r`.

Bad startup arguments are misuse too: a `StartupException` thrown while `RunOrProcessAsync` starts the app (at the
prompt or with `-p`), also when a validator refuses the record or a setting (`--UserInterface:CommandPrompt=`), is
written to stderr and the run returns 64 without running a line. `app.Arguments<T>()` throws it while the app is
configured, before `RunOrProcessAsync`, so `Main` catches it and returns 64 itself, as the booking
sample does ([What fails at startup](getting-started.md#what-fails-at-startup)).

Any other exception while building the app (a command without a handler, a failing `OnStart`) is thrown from
`RunOrProcessAsync` as from `RunAsync`; catch it in `Main` and return your own code, as the booking sample
returns 1.

```powershell
app --orders o.json -p "ListOrders(C42)"
echo $LASTEXITCODE                      # 0
app --orders o.json -p --script orders.cmdr --continue
if ($LASTEXITCODE -ne 0) { throw "orders.cmdr failed with $LASTEXITCODE" }
```

## Output in a `-p` run

The lines' outcomes go to the outputs the app attached, as at the prompt, but no prompt is written and
nothing is read from `app.Input`. At the end the session is closed, so every output gets the exit outcome
(unless `Exit()` already closed it). With no output attached, each outcome is one JSON line on
`app.Console.Output` and the exit outcome is left out: one JSON line for each line other than `Exit()`.

## JSON output with `--output json`

`--output json` makes any app scriptable without knowing its text: the app's console text is replaced by the
built-in JSON standard (see [Output and the prompt](output-and-prompt.md)), one JSON line per line on
`app.Console.Output` (stdout unless set).

* **Replaced:** the text outputs writing to the console, that is every `AddTextOutput` or `AddJsonOutput` on
  `app.Console.Output` or `Console.Out`. One JSON output takes their place, so an app JSON output on the console
  does not give two lines. The match is by writer, as the run starts: a text output on a writer the app built
  itself over stdout (such as `new StreamWriter(Console.OpenStandardOutput())`), or on a `Console.Out` captured
  before a later `Console.SetOut`, is not recognised and keeps writing its text next to the JSON.
* **Kept:** every other output: text or JSON outputs on a file or on `Console.Error`, custom `AddOutput` sinks and
  event outputs. They get every outcome as without the switch, the exit outcome at the end included.
* The JSON on the console leaves the exit outcome out, as the default does: one JSON line per line run.
* Exit codes do not change: the same 0, 1, 2, 70, 64 and 130 as without the switch, the line's error is in its JSON.
* `json` is the only value, written exactly so. `--output` works only with `-p`.

```powershell
app --orders o.json -p "ListOrders(C42)" --output json
(app --orders o.json -p "ListOrders(C42)" --output json | ConvertFrom-Json).value
app --orders o.json -p --script orders.cmdr --continue --output json | ConvertFrom-Json | Where-Object error
```

## `RunMode`: how the app was started

Text meant for a person at the prompt, such as a banner, does not belong in a `-p` run. The app's services
hold a `RunMode` for that:

| `RunMode` | Registered by |
|---|---|
| `Prompt` | `RunAsync`, and `RunOrProcessAsync` without `-p` |
| `Process` | `RunOrProcessAsync` with `-p` |
| `Embedded` | `BuildSessionAsync` (a form or service hosts the session) |

```csharp
app.OnStart(services => services.GetRequiredService<RunMode>() == RunMode.Prompt
    ? Console.Out.WriteAsync(Banner)
    : Task.CompletedTask);
```

Next: [Hosting the session in your own app](embedding.md).
