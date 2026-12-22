# Parity Matrix

The target engine must reproduce the ORPG functional scope before the legacy
projects can be deleted (W10-E/W10-F). This matrix maps every functional area to
its target packages and current status.

| Area | Legacy source | Target packages | Status |
|---|---|---|---|
| Classes, items, NPCs, shops, tilesets | `CryBits.Definitions` | W2-A | Review |
| Map/chunk model and collision | `CryBits.Persistence`, `CryBits.Client` | W2-B | In progress |
| Content bundle and compiler | `ContentService`, JSON loaders | W2-E, W2-F | W2-E merged; W2-F in review |
| Content workspace and service | Editor live content | W2-G, W2-H, W2-I | Blocked |
| Content validation | scattered editor checks | W2-D | Merged |
| Component/command/event contracts | `CryBits.Protocol`, `CryBits.Simulation` | W3-A, W3-B | W3-A in progress |
| Movement kernel | `MovementSystem` | W3-C | In review |
| Pathfinding | `Pathfinder` | W3-D | In review |
| ECS entity/component storage | `EntityRegistry`, `World` | W4-A..C | Blocked on W3-A |
| Zone/spatial/replication journal | `ChunkGrid`, `InterestManager` | W4-D | Merged |
| System scheduling | `HostPipelineBuilder` list | W4-E | Merged |
| Command/event buffers | `WorldEvents`, intents | W4-F | In progress |
| Combat, vitals, death, XP | `Simulation/Systems` | W4-G | Blocked |
| Inventory, equipment, hotbar, shops | `Simulation/Systems` | W4-H | Blocked |
| AI, spawning, respawn, chat | `Simulation/Systems` | W4-I | Blocked |
| Party and trade | `Host/Services` dictionaries | W4-J | Blocked |
| Character snapshots | `CharacterService`/JSON blob | W4-K | Blocked |
| Deterministic harness/replay | none | W4-L | Blocked |
| Wire schema and messages | `MemoryPack` union tags | W5-A, W5-B | W5-A/W5-B merged |
| Framing/versioning/handshake | `Transport`, `PacketDispatcher` | W5-C | Merged (W5-C2 hardening merged) |
| Snapshots/deltas/keyframes | `InterestManager`, broken keyframe | W5-D | Merged |
| Transport abstraction/loopback | `CryBits.Transport` | W5-E | In progress |
| QUIC transport | LiteNetLib | W5-F | In review (snapshot lane rework) |
| Durable models/contracts | linq2db entities | W6-A | In progress |
| EF Core providers/migrations | `CheckExistence` | W6-B | Merged; Docker gate before W7-H |
| Server composition/host | `Host`, `Server` | W7-A | Blocked on W2-H/W5-F |
| Sessions/auth/characters | static host services | W7-B, W7-C | Blocked |
| Tick/ingress | `WorldHost.Tick` | W7-D | Blocked |
| Interest/AOI | `InterestManager` | W7-E | Blocked |
| Replication/keyframes | delta encoder | W7-F | Blocked |
| Content agent/activation | `ContentService` | W7-G | Blocked |
| Persistence integration | synchronous saves | W7-H | Blocked |
| Admin/observability | console REPL | W7-I | Blocked |
| Multi-client integration | none | W7-J | Blocked |
| Presentation/replica | client `World` | W8-A | In progress |
| Client runtime/content cache | `Client.Framework` | W8-B | In progress (W8-A lane) |
| Prediction/reconciliation | absent | W8-C | In progress (W8-A lane) |
| Rendering seam | SFML leak | W8-D, W8-E | Blocked |
| Audio/input | SFML | W8-F | Blocked |
| Avalonia shell/HUD | Iguina | W8-G | Blocked |
| Client/offline hosts | `Client.Launcher` | W8-H | Blocked |
| Headless UI tests | none | W8-I | Blocked |
| Editor shell | Avalonia editors | W9-A | Blocked |
| Map editor/Skia | SFML blit | W9-B | Blocked |
| Definition/tileset editors | Avalonia+SFML | W9-C | Blocked |
| HUD/theme editors | Iguina preview | W9-D | Blocked |
| Localization/validation UI | none | W9-E | Blocked |
| Publish/promote/rollback | live save | W9-F | Blocked |
| Editor verification | none | W9-G | Blocked |
| Architecture tests | none | W10-A | Merged |
| Determinism CI | none | W10-B | Blocked on W4-L |
| Fault injection | none | W10-C | Blocked |
| Benchmarks | none | W10-D | Blocked |
| Parity sign-off | — | W10-E | Blocked |
| Legacy removal | — | W10-F | Blocked |
| Release pipeline | build only | W10-G | Blocked |

## Architectural mechanisms still missing

- QUIC transport and deterministic loopback
- Roslyn wire generator completion (W5-B in progress)
- Snapshot journal/keyframe recovery
- Interest management and alias tables
- Client prediction/reconciliation
- Content staging/publish/promote/rollback
- EF Core migrations and persistence workers
- Server session actors and ingress validation
- Avalonia UI and Skia editor canvas
- Determinism harness and multi-client fault injection
- Benchmarks and parity sign-off
