# Lessons

Short notes on things that cost real time and can happen again. Keep under ~3 KB.

## Test assemblies are scanned as apps

`QuickConsoleAppTests` runs `RunAsync` on the `UserInterfaceTest` assembly, so every **public** request
type in any test class becomes a command there. A new startup check (F1: handlers) makes unrelated test
types fail the app tests. Keep request types private unless an app test needs them as commands, and give
those a handler (or a factory registration in the `Run` helper).

## A running sample locks the build

A `ConsoleBookingApp` left open (often in a terminal tab) locks `ConsoleBookingApp/bin`, and the build
retries for a while, then fails with MSB3026/MSB3027. Close the app first. If it cannot be closed, build
and test with `--artifacts-path <scratch folder>` and run the exe from there.
