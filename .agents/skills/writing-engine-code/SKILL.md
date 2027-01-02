---
name: writing-engine-code
description: Defines how CryBits C# is written, covering immutable state, typed ids, results, allocation, async, naming and modern C# features. Use when writing, changing or reviewing any C# in src/CryBits.* or tests.
---

# Writing engine code

Prefer the version a game maker understands fastest. Delete before you add.

## Defaults

| Need | Use |
|---|---|
| Small value | `readonly record struct` |
| Definition, document, options | `sealed record` with `init`, `required` where it has no safe default |
| Collection in a public type | `ImmutableArray<T>`, default `[]` |
| Fixed small collection in a component | `[InlineArray]` |
| Identity | a typed id. Missing is `null` or an explicit `None`, never `default` or `Guid.Empty` |
| Expected failure | `Result<T>` with a stable `Error` code |
| Programmer error | exception |
| Closed set owned by the engine | `closed` record or `union`, matched completely. Not in components or per tick: they allocate |
| Set that modules extend | registration, never an enum |
| Service | constructor injection; `sealed` class |

Examples: [references/patterns.md](references/patterns.md). C# 15 and .NET 11, with their traps:
[references/modern-dotnet.md](references/modern-dotnet.md).

## Rules

- No mutable static state, service locator or `InternalsVisibleTo` for products.
- Small public surface. `internal` until something outside needs it. Public API has XML docs
  that say why and when, not the name again.
- Warnings are errors. A suppression has a reason beside it.
- CSharpier formats layout at 120 columns and `.editorconfig` owns style. Run `dotnet csharpier format .`; never use `dotnet format` for whitespace.
- No `async void`, `.Result` or `.Wait()`. Pass `CancellationToken`. Queues are bounded.
- Hot paths (each tick, frame or packet) do not allocate: no LINQ, closures, boxing or string
  formatting. Elsewhere, prefer clear code.
- Measure before optimizing. A `perf` commit contains before and after numbers.
- Comments explain a constraint the code cannot show. No history, no ticket numbers.
- An abstraction needs two real users today, or a boundary from `website/src/content/docs/architecture`.

## Packages

Versions are central in `Directory.Packages.props`. Look up the current documentation of the
version used there before calling an unfamiliar API. A new package needs the
`making-decisions` skill.
