# CryBits Architecture Documentation

A complete, source-cited description of the CryBits 2D ORPG engine, written to let an AI or senior engineer perform a full architectural review and restructuring without first reading every file.

## What this is

- **Descriptive, not prescriptive.** The subsystem documents state what exists and how it works. Judgement and decision support are isolated in `13-restructure-readiness.md`.
- **Source-cited.** Claims carry `path:line` references against `src/`.
- **Current-state.** It documents the SFML/LiteNetLib codebase as it exists, not the in-progress MonoGame migration.

## Read in this order

| # | Document | Covers |
|---|---|---|
| 00 | [Overview](00-overview.md) | What the engine is, process topology, project graph, data path, glossary, document map |
| 01 | [Build & Project Graph](01-build-and-project-graph.md) | Projects, real reference edges, packages, MSBuild, output folders, CI, launch matrix |
| 02 | [Foundations & Definitions](02-foundations-definitions.md) | Content model, `Definition`, catalog, config, every definition type and field |
| 03 | [Protocol & Transport](03-protocol-and-transport.md) | Packets, MemoryPack union tags, tag registries, `ITransport`, UDP and loopback |
| 04 | [Simulation Core](04-simulation-core.md) | ECS storage, `World`, events, ticks, intents, `ChunkGrid`, `Pathfinder`, spawners, formulas |
| 05 | [Simulation Systems](05-simulation-systems.md) | All 16 systems, per-system algorithms, ordering matrix, rules inventory, tunables |
| 06 | [Host & Server](06-host-and-server.md) | DI composition, startup, tick loop, sessions, dispatch, replication, services, console |
| 07 | [Persistence & Data](07-persistence-and-data.md) | SQLite schema, repositories, JSON content, map files, on-disk layout, save cadence |
| 08 | [Client Runtime](08-client-runtime.md) | Client loop, mirror world, scheduler, snapshot apply, prediction, rendering, input, audio |
| 09 | [Client UI](09-client-ui.md) | Iguina model, screens, `LayoutBuilder`, all views/VMs, `SlotGrid`, data binding |
| 10 | [Editors](10-editors.md) | Avalonia shell, SFML blit interop, map editor, layout editor, content RPC |
| 11 | [Client Framework & Launcher](11-client-framework-and-launcher.md) | Shared client infra, assets, connection, options, online/offline launcher |
| 12 | [Runtime Flows](12-runtime-flows.md) | End-to-end sequences across every project boundary |
| 13 | [Restructure Readiness](13-restructure-readiness.md) | Invariants, seams, duplication, change-impact matrix, required decisions, risk map |

`_TEMPLATE.md` is the authoring contract used for documents 01–11 (twelve fixed sections). Documents 00, 12 and 13 deviate deliberately: they are cross-cutting views, not subsystem views.

## Coverage

| Project | Sources | Documented in |
|---|---|---|
| `CryBits.Definitions` | 42 files / 614 lines | 02 |
| `CryBits.Protocol` | 23 / 492 | 03 |
| `CryBits.Transport` | 6 / 239 | 03 |
| `CryBits.Simulation` | 90 / 3,118 | 04, 05 |
| `CryBits.Persistence` | 10 / 321 | 07 |
| `CryBits.Host` | 31 / 1,973 | 06 |
| `CryBits.Server` | 8 / 759 | 06 |
| `CryBits.Client.Framework` | 19 / 1,174 | 11 (plus 08, 09, 10 for usage) |
| `CryBits.Client` | 113 / 6,098 | 08 (non-UI), 09 (UI) |
| `CryBits.Client.Launcher` | 3 / 262 | 11 |
| `CryBits.Editors` | 65 / 6,167 | 10 |

Total: 410 C# files, ~21k lines, plus 20 `.axaml` files and 11 `.csproj` files.

## How to use this for a restructure

1. Read `00` for the model, then `12` for the behaviours that must keep working.
2. Read `13` §2 (invariants) and §7 (emergent behaviour) before proposing any change.
3. Use `13` §5 (change-impact matrix) to scope work per goal, and §6 to identify decisions that must be made first.
4. Use each subsystem document's §11 "Cross-Cutting Observations" as the list of things a restructure must resolve, and §12 "Open Questions" as the list of gaps the source does not answer.
5. Use each document's §4 "Directory & File Map" as the authoritative file inventory for that area.

## Conventions used

- Citations are `path:line` relative to the repository root, e.g. `src/CryBits.Host/Core/WorldHost.cs:45`.
- "Fact" language means verified against source; unverifiable items are listed under Open Questions.
- Diagrams are ASCII and represent current wiring, not intended design.
- The word "layer" refers to project boundaries only; the engine has no formal layering enforcement.
