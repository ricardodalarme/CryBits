# Project layers

The code as it is today, enforced by `tests/CryBits.Tests.Architecture`. The target is 16
projects ([ADR-068](../../../../docs/decisions/0068-from-37-projects-to-about-17.md)). Change this page and the tests together.

A project references only its own layer or lower ones. Composition roots may reference what they
compose.

| Layer | Projects | May reference |
|---|---|---|
| 0 Foundation | `Core` | — |
| 0 Foundation | `Content` | `Core` |
| 0 Foundation | `Content.Format` | `Core`, `Content` |
| 0 Foundation | `Protocol` | `Core` |
| 0 Foundation | `Net` | `Core` |
| 1 Content tooling | `Content.Compiler`, `Content.Workspace`, `Content.Cli` | foundation + content tooling below them |
| 2 Simulation | `Simulation.Contracts` | `Core`, `Content` |
| 2 Simulation | `Simulation.Movement` | `Core`, `Content`, `Simulation.Contracts` |
| 2 Simulation | `Simulation` | `Core`, `Content`, `Simulation.Contracts`, `Simulation.Movement` |
| 2 Simulation | `Simulation.Harness` | simulation + foundation |
| 3 Persistence | `Persistence` | `Core`, `Content` |
| 3 Persistence | `Persistence.EntityFrameworkCore` | `Core`, `Content`, `Persistence` |
| 4 Server | `Server` | server-layer + `Core`, `Content`, `Protocol`, `Net`, `Simulation*`, `Persistence` |
| 4 Server | `Server.Composition` | all server-layer projects + EF provider |
| 4 Server | `Server.Host` | `Server.Composition` |
| 5 Client | `Presentation` | `Core`, `Content` |
| 5 Client | `Client.Runtime` | foundation + `Simulation.Contracts`, `Simulation.Movement`, `Presentation`, `Input` |
| 5 Client | `Rendering`, `Rendering.MonoGame`, `Rendering.Skia`, `Input` | presentation/foundation |
| 5 Client | `Client.Composition`, `Client.Host`, `Mcp` | client-layer below them |
| 6 Editors | `Editors` | foundation, content tooling, `Rendering`, `Rendering.Skia` |
| 7 Verification | `Testing`, `Tests.*`, `Benchmarks` | everything they test |

## Forbidden edges

- `Simulation → Protocol | Net | Persistence | Rendering | UI | Content.Format`
- `Client.Runtime → Simulation` (the server ECS)
- `Editors → Server | Protocol | Net | Simulation | Persistence`
- `Content →` any serialization library, file I/O, JSON, database, or logging
- Any product assembly → `InternalsVisibleTo`
