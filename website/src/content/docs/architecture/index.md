---
title: "CryBits architecture"
---

CryBits is a C# engine for making 2D online RPGs. You design a world in an editor,
add your own rules in C#, and run a server that players connect to.

This page describes the **target**. What works today is in [the roadmap](/roadmap/).

| Page | Covers |
|---|---|
| This page | The big picture, projects, rules |
| [Modules and scripts](/architecture/modules/) | How features plug in, and how a game adds its own |
| [Gameplay](/architecture/gameplay/) | Stats, effects, spells, events, dialogue, quests |
| [Server and simulation](/architecture/server/) | Ticks, zones, ECS, saving, faults |
| [Networking](/architecture/networking/) | Login, transport, snapshots, prediction |
| [Security](/architecture/security/) | TLS login, connect tokens, encrypted game traffic, threats |
| [Client](/architecture/client/) | Drawing, game interface, input |
| [Content and editor](/architecture/content-and-editor/) | Project folder, compiler, editor, live reload |
| [AI agents](/architecture/agents/) | How agents make, test and play a game |

## Who it serves

| Person | Needs | Gets |
|---|---|---|
| Game designer | Maps, items, NPCs and quests without code | The editor and a local project folder |
| Game scripter | Small custom behaviour, no setup | C# scripts, compiled by the editor (not built yet) |
| Game programmer | New mechanics without forking | Modules in C# |
| Server owner | A stable server to run and update | One server program, SQLite or PostgreSQL |
| Engine contributor | To change one thing without learning everything | Few projects, clear boundaries |

When goals conflict, the order is: simple for the game maker, safe for players'
data, fast.

## The big picture

```mermaid
flowchart LR
    subgraph make["Making the game"]
        editor["Editor"]
        folder[("Game folder in Git<br/>JSON, images, audio")]
        code["Your C# modules"]
    end
    subgraph run["Running the game"]
        server["Server<br/>decides everything"]
        db[("SQLite or<br/>PostgreSQL")]
        c1["Client"]
        c2["Client"]
    end
    editor <--> folder
    folder -->|compiled bundle| server
    code --> server
    code --> editor
    code --> c1
    server <--> db
    server <-->|commands and snapshots| c1
    server <-->|commands and snapshots| c2
```

Players use Windows, macOS or Linux. Phones stay possible because MonoGame supports them, but
nothing is tested there. Browsers are not planned: they cannot use UDP directly.

Single-player is the client starting a local server program. There is no separate
offline game.

## Projects

```mermaid
flowchart BT
    core["Core<br/>ids, math, time, random"]
    processes["Processes<br/>local server launcher"]
    codegen["CodeGen<br/>C# contract generator"]
    content["Content<br/>definitions, maps, bundle"]
    contracts["Contracts<br/>module API, wire format,<br/>position, movement kernel"]
    sim["Simulation<br/>ECS, scheduler, zones"]
    shared["Gameplay.Shared<br/>built-in components,<br/>commands, events"]
    rpg["Gameplay.Server<br/>built-in systems, effects,<br/>conditions, movement rules"]
    net["Networking<br/>transport, snapshots"]
    pers["Persistence"]
    server["Server"]
    render["Rendering<br/>draw lists, camera"]
    client["Client<br/>replica, prediction,<br/>MonoGame and Gum"]
    pipeline["Content.Pipeline<br/>load, validate, compile"]
    editor["Editor<br/>Avalonia, Skia backend"]
    testing["Testing<br/>test scenarios"]
    serverapp["Server.App"]
    clientapp["Client.Desktop"]
    cli["Cli"]
    content --> core
    contracts --> codegen
    contracts --> content
    contracts --> core
    pipeline --> content
    pipeline --> core
    sim --> content
    sim --> contracts
    sim --> core
    shared --> codegen
    shared --> content
    shared --> contracts
    shared --> core
    rpg --> content
    rpg --> contracts
    rpg --> core
    rpg --> shared
    rpg --> sim
    net --> codegen
    net --> contracts
    net --> core
    pers --> content
    pers --> core
    render --> content
    render --> contracts
    render --> core
    testing --> content
    testing --> contracts
    testing --> core
    testing --> sim
    testing --> shared
    testing --> rpg
    server --> content
    server --> contracts
    server --> core
    server --> net
    server --> pers
    server --> sim
    server --> shared
    server --> rpg
    client --> content
    client --> contracts
    client --> core
    client --> net
    client --> render
    client --> shared
    editor --> content
    editor --> pipeline
    editor --> contracts
    editor --> core
    editor --> processes
    editor --> render
    editor --> shared
    serverapp --> server
    clientapp --> client
    clientapp --> processes
    cli --> client
    cli --> content
    cli --> pipeline
    cli --> contracts
    cli --> core
    cli --> processes
    cli --> pers
    cli --> render
    cli --> net
    cli --> server
    cli --> shared
    cli --> rpg
```

Arrows mean "depends on". Editor and client share scene building, camera and draw lists.
The editor never loads MonoGame and never reaches networking, the server or the database.

```text
src/       Core  Processes  Content  Content.Pipeline  Contracts  Simulation  Gameplay.Shared
           Gameplay.Server  Networking  Persistence  Server  Rendering  Client  Editor
           CodeGen  Server.App  Client.Desktop  Cli
tests/     18 test projects: 16 per area, plus EndToEnd and Architecture; Testing is the
           shared test library, not a test project
benchmarks/ load and micro benchmarks
samples/   a small demo game with its example module
```

`Contracts` and `Simulation` hold the engine. `Gameplay.Shared` and `Gameplay.Server` hold the built-in
gameplay, in the same shape as a game's own module, so it can only use what games can use
([ADR-088](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0088-built-in-gameplay-has-its-own-projects.md)). To decide where something goes,
ask: would a farming game without combat still need it? If yes, it is engine. If no, it is gameplay.

The compiler guards these lines:

- `Contracts`, `Simulation`, `Networking`, `Persistence` and `Rendering` never see `Gameplay.*`.
- `Client` and `Editor` never see `Gameplay.Server`.

Tests guard this:

- Only a known, shrinking list of files in `Server` uses `Gameplay.Server`.

`Server.App` and `Client.Desktop` only start `Server` and `Client`. `Cli` is the `crybits` command:
it builds and validates content, and `crybits mcp` plays the game for an AI agent, which is why
it also uses `Client`, and `Server` to play a recording again inside the tools.

The code follows this layout ([ADR-068](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0068-from-37-projects-to-about-17.md)).

A project exists when it ships separately or when the compiler must enforce a
boundary. Everything else is a folder.

Where things go:

1. Gameplay goes in a feature folder with the same name in every project.
2. Engine code goes in a folder named for its job. No `Common`, `Shared`, `Services` or `Models`.
3. If two features need a type, the lower one owns it. If neither is lower, it belongs to the engine.
4. A namespace is the project plus the folder. A test has the same folder path as its code.
5. A fact has one route: a saved or visible value is a declared component, a request is a command, something that happened
   is an event.

The engine ships as binaries. Game makers bring their own assets and game folder.

`Client` holds what every device shares and starts no program; what only a desktop has (window size, full screen, the
local server program) is in `Client.Desktop`. Session, prediction, replica, connection and feature state use neither
MonoGame nor Gum, and a test keeps it so.

## Rules that do not change

1. **The server decides.** The client sends requests and shows results.
2. **The client never contains server code.** It shares contracts and the movement
   kernel only.
3. **The simulation is deterministic.** Integers only, seeded random streams, no wall
   clock. The same inputs give the same state hash on every OS.
4. **The simulation knows nothing about** networking, databases, files or screens.
5. **All world changes go through the ECS write API.** Components are immutable
   unmanaged structs.
6. **Network threads only enqueue.** They never touch the world.
7. **The tick never waits** for a database, file or socket.
8. **Published content is immutable** and identified by its hash.
9. **Saving never skips silently.** A failed save is visible.
10. **Built-in features use the public module API.** No private route.
11. **On disk, things are named, not numbered** ([ADR-071](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0071-names-are-identity-numbers-are-derived.md)).
12. **Every boundary above has a test.** `tests/CryBits.Architecture.Tests` checks the project
    graph and third-party stacks; [AGENTS.md](https://github.com/ricardodalarme/CryBits/blob/main/AGENTS.md) and these pages hold the rules.

## Technology

| Area | Choice | Why |
|---|---|---|
| Language | C# 15 on .NET 11 | Unions and closed hierarchies are released features |
| Simulation | Own sparse-set ECS | Already built and tested; needs dirty tracking and replay |
| Game drawing and sound | MonoGame | Proven, with shaders, sound and gamepads |
| Game interface | Gum | Visual editor for game makers; runs inside MonoGame |
| Editor interface | Avalonia with Nox | Mature desktop controls, a theme made for editors, movable panels |
| Editor map drawing | SkiaSharp | Already part of Avalonia; runs the same draw list |
| Transport | LiteNetLib over UDP | Unreliable delivery, no native install |
| Login | TLS | Standard and well reviewed |
| Database | EF Core, SQLite or PostgreSQL | Zero setup locally, solid when hosted |
| Telemetry | OpenTelemetry | Works with any dashboard |
| Tests | xUnit v3 | Already in place |

Rejected: switching to Arch, Friflo or another ECS library. Published benchmarks
favour some of them, but the engine relies on its own change tracking, stable order
and replay. Reconsider only if a benchmark shows the ECS is the bottleneck.
