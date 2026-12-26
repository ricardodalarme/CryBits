# Project layers

Enforced by `tests/CryBits.Architecture.Tests`, on the project files and on the compiled
assemblies, so a type that arrives through another project's reference counts too. The layout
is [ADR-068](../../../../docs/decisions/0068-from-37-projects-to-about-17.md). Change this page
and the tests together. All names start with `CryBits.`.

| Project | Holds | May use |
|---|---|---|
| `Core` | ids, math, time, random | — |
| `Content` | definitions, maps, bundle reading and writing | `Core` |
| `Content.Pipeline` | load, validate, compile, editing workspace | `Core`, `Content` |
| `Contracts` | components, commands, events, module API, movement kernel | `Core`, `Content` |
| `Simulation` | ECS, scheduler, zones, server side of modules | `Core`, `Content`, `Contracts` |
| `Testing` | scenarios, replay, invariants | `Core`, `Content`, `Contracts`, `Simulation` |
| `Networking` | transport, messages, handshake, snapshots | `Core`, `Content`, `Contracts`, `CodeGen` |
| `CodeGen` | source generator for contract types | — |
| `Persistence` | records, repositories, EF Core (`EntityFrameworkCore/`) | `Core`, `Content` |
| `Server` | sessions, ticking, replication, composition | `Core`, `Content`, `Contracts`, `Networking`, `Simulation`, `Persistence`, `CodeGen` |
| `Server.App` | the server program | `Core`, `Server` |
| `Rendering` | draw lists, camera, views; no backend | `Core`, `Content` |
| `Client` | replica, prediction, MonoGame, input, Gum, client side of modules | `Core`, `Content`, `Contracts`, `Networking`, `Rendering` |
| `Client.Desktop` | the client program | `Client` |
| `Editor` | Avalonia editor and its Skia backend | `Core`, `Content`, `Content.Pipeline`, `Contracts`, `Rendering` |
| `Cli` | `crybits build`, `validate`, `mcp` | `Core`, `Content`, `Content.Pipeline`, `Contracts`, `Rendering`, `Client`, `Networking`, `Persistence`, `Server` |

## Third-party stacks

| Stack | Only in |
|---|---|
| LiteNetLib | `Networking` |
| MonoGame, Gum | `Client` |
| Avalonia | `Editor` |
| SkiaSharp | `Editor`, `Content.Pipeline` |
| EF Core, database providers | `Persistence`, `Server` |

## Also forbidden

- `Content →` any database, or file I/O
- `Client/Input →` the rest of the client, the simulation, or a backend
- Any product assembly → `InternalsVisibleTo`
