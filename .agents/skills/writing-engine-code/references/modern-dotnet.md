# C# 15 and .NET 11 in this engine

Use a new feature when it makes code simpler or removes a dependency, not because it is new.
Details: [C# 15](https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-15) and
[.NET 11](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/overview).

## Language

| Feature | Use it for | Not for |
|---|---|---|
| `union` | Results with a few known cases, such as a login answer | ECS components, commands, events, anything per tick |
| `closed record` | Fixed families of documents or steps inside one project | Effects, conditions and commands, which modules extend |
| Labeled `break` and `continue` | Grid and collision loops that used a flag or `goto` | |
| `[with(capacity: n), ..]` | Known sizes and string comparers | |
| Extension members | Helpers on types we do not own | Hiding a slow lookup behind an indexer |
| Memory safety preview | Nothing yet: it needs a preview language version | |

A union holds a reference, so it is not `unmanaged`, and storing a struct in it allocates (24
bytes for one `int`, measured on SDK 11.0.101). For hot data use a `readonly record struct` with
a kind field.

Match unions and closed types without a default arm, so a new case becomes a compiler warning,
which is an error here. `closed` stops at the project border, so a module cannot add a case.

## Libraries

| Need | .NET 11 offers | Note |
|---|---|---|
| Smaller content bundles | Zstandard in `System.IO.Compression` | Measure against the current format first |
| Replays and logs from agents | JSON Lines in `System.Text.Json` | Development files, not network traffic |
| Union in a tool's JSON | `System.Text.Json` support | A union of similar cases needs a kind field to read back. Content uses named types from registration |
| Starting server and client from the editor | New `Process` run, capture and signal APIs | Use instead of hand-written pipe reading |
| Read-only streams over memory | `ReadOnlyMemoryStream` | Avoids a copy |
| Checking options that need I/O | Asynchronous options validation | Fails at startup |
| Key exchange | `X25519DiffieHellman` | Only if ADR-063's design needs it. Never design your own protocol |

Not in the simulation: `Random` and its new generic methods, `Half`, `float` and decimal types.
They break the integer and seeded rules.

## Runtime

- **Runtime async** can make server I/O cheaper. Switch it on only with numbers from E09-09.
- **Hardware:** .NET 11 needs newer x64 and Arm64 instructions than before. State the minimum
  processor for players in the export guide (E12-06).
- **NativeAOT:** possible later for the server without scripts. The editor and scripts need
  reflection or Roslyn, so do not promise it.

## Tools

- `dotnet test` accepts `--timeout`, `--maximum-failed-tests` and `--no-dependencies`.
- Small tools can be one file, run with `dotnet run tool.cs`.
