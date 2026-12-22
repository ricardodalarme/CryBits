# ADR-074: Three levels: events, C# scripts and modules

**Status:** accepted · 2026-12-22

CryBits is offered as a download that runs without the .NET SDK. Users extend a game at
three levels:

| Level | For | How |
|---|---|---|
| Events | Everyone | The editor: conditions, effects, commands, formulas |
| Scripts | People who want custom behaviour | C# files in the game's `scripts/` folder |
| Modules | C# developers | Projects that reference the NuGet packages |

Scripts are ordinary C#, compiled with Roslyn by the editor and the command line tool.
They use a small, beginner-friendly API over the same engine that modules use.

**Why C#.** One language and one API, errors with file and line, and a script can grow
into a module. The repository already uses Roslyn.

**Evidence.** On one Mac, a self-contained .NET 11 program with no SDK visible compiled,
loaded and ran a script. The first compile took about 2 s and later ones about 0.1 s. A
typing mistake gave its line and column. Calls to files, `System.Random` and
floating-point numbers were detected. Windows and Linux are untested.

**Alternatives.** Lua (Lua-CSharp) is easier to start with, but is a second API with
decimal numbers. It is the fallback if C# proves too hard for users. WebAssembly isolates
code better, but is too complex for beginners.

**Consequences.**
- Scripts run on the server only and are never sent to players. An exported game contains
  them compiled, not as source.
- Compilation uses bundled reference assemblies, so it does not depend on the machine.
- An approved API list keeps scripts deterministic and catches mistakes. **It is not a
  security boundary**: .NET cannot safely run untrusted code inside a trusted process.
  The editor warns before running a project from someone else.
- Scripts load at startup. Changing one restarts the development server, because
  unloading assemblies is not reliable. Content still reloads live.
- A script that never returns blocks the server. A watchdog must name it and restart.
- Hosts that load scripts cannot use Native AOT.
- If a common need requires a script, improve the event editor.
