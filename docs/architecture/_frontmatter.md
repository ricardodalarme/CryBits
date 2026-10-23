# CryBits Engine — Complete Architecture Reference

> **What this is.** A single, self-contained description of the CryBits 2D ORPG engine as it exists in source: every project, every subsystem, every runtime flow, and the structural facts that constrain changing it. It was assembled from fourteen source-cited subsystem documents and is intended to be the *only* input a reviewer needs in order to redesign the engine.
>
> **What this is not.** It is not a proposal, a migration plan, or a set of recommendations. Parts 1–13 are descriptive. Part 14 isolates the invariants, seams, duplications, and decision points that any redesign has to account for.
>
> **Source of truth.** Everything here was derived from `src/` at the time of writing: 11 projects, 410 C# files, ~21,000 lines, 20 `.axaml` files, 11 `.csproj` files. Citations of the form `path:line` refer to files in the repository and remain valid regardless of how this document is reorganized.
>
> **Currency.** The repository is mid-migration from SFML 3 + LiteNetLib toward MonoGame. This document describes the SFML/LiteNetLib state that is actually in `src/`, not the intended future state.

## How to use this document

1. Read **Parts 1, 13 and 14** for the mental model, the end-to-end behaviours, and the structural constraints.
2. Read the remaining Parts for ground truth on a specific area before changing it.
3. Every Part follows the same twelve-section shape (purpose, position, vocabulary, file map, core types, execution model, data model, contracts, configuration, extension points, cross-cutting observations, open questions), except Parts 1, 13 and 14 which are cross-cutting views.
4. Where a Part says "see Part N", that is the consolidated equivalent of the original per-file cross-reference.

## Part map

| Part | Original document | Covers |
|---|---|---|
| 1 | `00-overview.md` | Engine model, process topology, project graph, data path, glossary, document map |
| 2 | `01-build-and-project-graph.md` | Projects, real reference edges, packages, MSBuild, output folders, CI, launch matrix |
| 3 | `02-foundations-definitions.md` | Content model, `Definition`, catalog, config, every definition type and field |
| 4 | `03-protocol-and-transport.md` | Packets, MemoryPack union tags, tag registries, `ITransport`, UDP and loopback |
| 5 | `04-simulation-core.md` | ECS storage, `World`, events, ticks, intents, `ChunkGrid`, `Pathfinder`, spawners, formulas |
| 6 | `05-simulation-systems.md` | All 16 systems, per-system algorithms, ordering matrix, rules inventory, tunables |
| 7 | `06-host-and-server.md` | DI composition, startup, tick loop, sessions, dispatch, replication, services, console |
| 8 | `07-persistence-and-data.md` | SQLite schema, repositories, JSON content, map files, on-disk layout, save cadence |
| 9 | `08-client-runtime.md` | Client loop, mirror world, scheduler, snapshot apply, prediction, rendering, input, audio |
| 10 | `09-client-ui.md` | Iguina model, screens, `LayoutBuilder`, all views/VMs, `SlotGrid`, data binding |
| 11 | `10-editors.md` | Avalonia shell, SFML blit interop, map editor, layout editor, content RPC |
| 12 | `11-client-framework-and-launcher.md` | Shared client infra, assets, connection, options, online/offline launcher |
| 13 | `12-runtime-flows.md` | Nineteen end-to-end sequences across every project boundary |
| 14 | `13-restructure-readiness.md` | Invariants, seams, duplication, change-impact matrix, required decisions, risk map |
| A | `_TEMPLATE.md` | The twelve-section authoring contract used for Parts 2–12 |

## Conventions

- **Citations** are `path:line` relative to the repository root, e.g. `src/CryBits.Host/Core/WorldHost.cs:45`.
- **"Fact" language** means verified against source. Anything the source does not answer is listed under a Part's *Open Questions*.
- **Diagrams** are ASCII and represent current wiring, not intended design.
- **"Layer"** refers to project boundaries only; the engine enforces no formal layering.
- Numbers quoted (tick rate, chunk size, radii, timeouts) are the live constants in source, not targets.

---
