---
name: project-status
description: Quick project-aware summary of Commandeer (segments, what is done, open slice, next slices, sample app state, tool versions) before coding. Use for "project status", "where are we", "what's next".
---

# Project status

Use this when you need a quick project-aware summary before coding.

Review the repository and answer using these rules:

1. Commandeer is the product: text and attach access to CQRS handlers. The CQRS core only makes things
   easier; the value is in the layers above it (structured console tools, `-p` automation, `-r` into live
   apps). Today's projects: `Commandeer.Cqrs.Abstractions` (contracts), `Commandeer.Cqrs` (dispatcher) and
   `Commandeer.Console` (binder, parser, registry, session, console host, `IConsoleShell`). The full package set
   is `Commandeer.Cqrs.Abstractions`, `Commandeer.Cqrs`, `Commandeer.App`, `Commandeer.Console`, `Commandeer.Cmd` and `Commandeer.Asp`
   (design 2.2, plan N1–N6).
2. `samples/BookingApp` is only a sample consumer. Mention it briefly and never as the main product.
3. The plan is `docs/commandeer-implementation-plan.md`, the target design is
   `docs/commandeer-framework-design.md`, and the CQRS state is `docs/commandeer-cqrs.md`.
4. Summarize:
   - per segment: what is implemented (check the code, not only the docs) and what is open,
   - the open slice in `docs/slices/` if there is one, and how far its examples are,
   - the next slices from the plan's suggested order (section 4) that are not ticked in the checklist
     (section 7),
   - the open questions for the owner in the design doc (section 9) that block the next slices,
   - whether docs and code disagree (a ticked slice that is not in the code, or the reverse),
   - build and test state: run `dotnet build` and `dotnet test` and report the counts,
   - git: current branch, commits ahead of `origin`, uncommitted changes,
   - versions: target framework, `Microsoft.Extensions.*` packages, NUnit.
5. Keep the answer practical and implementation-oriented.
