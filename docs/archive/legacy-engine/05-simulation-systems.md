# Simulation Systems

## 1. Purpose & Scope

This document covers `CryBits.Simulation.Systems` — the ordered set of `ISimulationSystem` implementations that constitute the authoritative 20 Hz server tick — together with the core execution primitives they run on (`World`, `TickPipeline`, `Tick`, `CommandBuffer`, `WorldEvents`), the component shapes they read and write, and the two host-side services (`TradeService`, `PartyService`) that hold gameplay state *outside* the simulation. Gameplay covered here: regeneration, NPC decision-making and path following, tile movement, melee combat, aggro, XP/leveling, death/respawn, loot, equipment, inventory, hotbar, shops, chat, and NPC respawn scheduling.

It is not the networking, persistence, or replication layer. It also does not own party membership or trade session state: those live in `CryBits.Host.Services.Party` and `CryBits.Host.Services.Trade` and only touch the simulation through two intents and one component (see §11.3).

## 2. Position in the Architecture

`CryBits.Simulation` is a class library (`src/CryBits.Simulation/CryBits.Simulation.csproj`) referencing only `CryBits.Definitions` and `CryBits.Protocol`. Nothing in `CryBits.Host` is referenced from it; the dependency direction is Host → Simulation, never the reverse.

| Consumer | How it uses the systems | Evidence |
| --- | --- | --- |
| `CryBits.Server` (dedicated server) | Builds the one pipeline singleton at startup | `src/CryBits.Server/Program.cs:97` |
| `CryBits.Client.Launcher` (embedded/offline host) | Builds the same pipeline with the same builder | `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:81` |
| `CryBits.Host` (`WorldHost`) | Drives `TickPipeline.Execute` once per `Tick` | `src/CryBits.Host/Core/WorldHost.cs:45-59` |
| `CryBits.Client` | References the assembly for component/intent/event *types* only; runs its own separate `IClientSystem` list | `src/CryBits.Client/Systems/IClientSystem.cs`, `src/CryBits.Client/Systems/SystemScheduler.cs` |

The systems below execute only inside the server process (or the embedded offline host in the launcher). The client never executes `ISimulationSystem`.

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
| --- | --- | --- |
| Tick | One immutable record carrying `TickNumber`, an `IntentBuffer`, and an `EventBuffer`. A new `Tick` is constructed every simulation step; buffers are never reused. | `src/CryBits.Simulation/Core/Tick.cs:6-9` |
| Intent | Player-originated (or NPC-originated) request consumed by systems in the order they are enqueued. Base record carries `SourceEntityId`. | `src/CryBits.Simulation/Intents/Intent.cs:3` |
| Intent funnel | Thread-safe queue between packet handlers and the tick loop; drained once per tick into `Tick.Intents`. | `src/CryBits.Host/Ingress/IntentFunnel.cs:5-29`, `src/CryBits.Host/Core/WorldHost.cs:53-55` |
| Event | Simulation-emitted fact (`SimEvent`) placed in `Tick.Events`; consumed by later systems in the *same* tick, or by replication at the end of the tick. Discarded at tick end. | `src/CryBits.Simulation/Events/SimEvent.cs:3`, `src/CryBits.Simulation/Events/EventBuffer.cs:3-15` |
| Component | Immutable `record` stored per entity-type in `EntityRegistry`; mutations are whole-record replacements via `World.Set`/`World.Update`. | `src/CryBits.Simulation/Core/EntityRegistry.cs:47-73`, `src/CryBits.Simulation/Core/World.Entity.cs:32-56` |
| Tag component | Zero-field record used purely as a marker (`PlayerTag`, `NpcTag`, `CollidableTag`, `GroundItemTag`, `MapLoadingTag`). | `src/CryBits.Simulation/Components/` |
| System | A stateless-across-ticks `ISimulationSystem` with `void Execute(World world, Tick tick)`; some hold private tick counters (`_lastTick`, `_lastRegenTick`) or private queues (`_pendingRespawns`). | `src/CryBits.Simulation/Systems/ISimulationSystem.cs:5-8` |
| Command buffer | Deferred mutations flushed at the end of a system, so the system can iterate entities while planning writes. | `src/CryBits.Simulation/Core/CommandBuffer.cs:3-47` |
| Dirty tracking | Set of entity ids marked on any `Set`/`Remove`; consumed by `DeltaReplicator` and cleared at end of tick. | `src/CryBits.Simulation/Core/DirtyTracking.cs:3-12`, `src/CryBits.Host/Replication/DeltaReplicator.cs:21-33` |
| Chunk | 32×32 tile spatial bucket (`ChunkSize = 32`); entities are indexed into chunks on `Position` add/move/remove. | `src/CryBits.Simulation/Spatial/ChunkGrid.cs:12`, `src/CryBits.Simulation/Core/World.cs:26-34` |
| Neighbourhood | 5×5 chunk window (`GetNeighborhood(center, radius = 2)`), i.e. 160×160 tiles, used for NPC target scan and client AOI. | `src/CryBits.Simulation/Spatial/ChunkGrid.cs:53-60` |
| TickCount | `World.TickCount`, incremented at the start of `WorldHost.Tick()`; used by all timers in the systems (no wall-clock time). | `src/CryBits.Simulation/Core/World.cs:13`, `src/CryBits.Host/Core/WorldHost.cs:47` |

## 4. Directory & File Map

| File | Lines | Responsibility |
| --- | --- | --- |
| `Systems/ISimulationSystem.cs` | 8 | The single system contract: `Execute(World, Tick)`. |
| `Systems/Chat/ChatSystem.cs` | 71 | Routes `ChatMessageIntent` to global/map/private/local recipient sets as `ChatMessageEvent`. |
| `Systems/Combat/CombatSystem.cs` | 148 | Resolves `AttackIntent` into damage, cooldown, `AttackHit`, and combat/death events. |
| `Systems/Combat/AggroSystem.cs` | 24 | Turns a landed `CombatAttackEvent` into an NPC `TargetId` if the NPC had none. |
| `Systems/Combat/DeathSystem.cs` | 69 | Processes death events: player respawn-at-class-spawn, NPC loot roll + entity destruction. |
| `Systems/Inventory/EquipmentSystem.cs` | 79 | Equips/unequips items and applies/subtracts `EquipAttribute` deltas to `AttributesComponent`. |
| `Systems/Inventory/InventorySystem.cs` | 285 | All inventory mutations (collect/drop/use/swap, give/take helpers, trade commit transfer). |
| `Systems/Inventory/GroundItemSystem.cs` | 31 | Spawns ground-item entities from `LootDroppedEvent`; destroys them at `DespawnTick`. |
| `Systems/Inventory/HotbarSystem.cs` | 89 | Hotbar slot assignment/swap/use; mirrors inventory swaps into hotbar references. |
| `Systems/Movement/MovementSystem.cs` | 56 | Applies `MoveIntent`: direction change and one-tile step with tile/entity collision. |
| `Systems/Movement/PathFollowSystem.cs` | 38 | Converts a `PathFollow` step into a `MoveIntent` at 2 Hz and advances the index. |
| `Systems/Npc/NpcBrainSystem.cs` | 154 | NPC target acquisition/validation and behaviour selection at 2 Hz. |
| `Systems/Npc/INpcBehavior.cs` | 9 | `Intent? GetNextAction(World, EntityId, Npc)` contract for NPC behaviours. |
| `Systems/Npc/Behaviors/IdleBehavior.cs` | 20 | Random 1-in-3 idle turn for `TurnRandomly` NPCs. |
| `Systems/Npc/Behaviors/WanderBehavior.cs` | 16 | Random 1-in-3 step in a random direction. |
| `Systems/Npc/Behaviors/AggressiveBehavior.cs` | 54 | Adjacent → face+attack; otherwise A* path to target. |
| `Systems/Npc/Behaviors/FleeBehavior.cs` | 33 | Paths to a point 4× the target offset away, capped at range 12. |
| `Systems/Progression/LevelingSystem.cs` | 154 | XP awards, level-ups, attribute point spending, party XP splitting. |
| `Systems/Regeneration/VitalsRegenSystem.cs` | 53 | Periodic HP/MP regeneration from Vitality/Intelligence. |
| `Systems/Shops/ShopSystem.cs` | 142 | Opens shops from attacked shopkeepers, buys, sells, closes on move/warp. |
| `Systems/Spawning/NpcRespawnSystem.cs` | 44 | Schedules and performs NPC respawns from `NpcDiedEvent`. |

Context files read for this document (not owned by it): `src/CryBits.Host/HostPipelineBuilder.cs`, `src/CryBits.Simulation/Core/{World,Tick,TickPipeline,CommandBuffer,WorldEvents,EntityRegistry,EntityId}.cs`, `src/CryBits.Simulation/Components/**`, `src/CryBits.Simulation/{SimulationConstants,ComponentTypes}.cs`, `src/CryBits.Simulation/{Formulas,Spatial,Spawners,Intents,Events}/**`, `src/CryBits.Host/Services/Trade/**`, `src/CryBits.Host/Services/Party/**`, `src/CryBits.Host/Ingress/IntentIngress.cs`.

## 5. Core Types

### 5.1 `ISimulationSystem` (interface)

```csharp
namespace CryBits.Simulation.Systems;
public interface ISimulationSystem
{
    void Execute(World world, Tick tick);
}
```

`src/CryBits.Simulation/Systems/ISimulationSystem.cs:5-8`. All 15 gameplay systems plus `DeltaReplicator` implement it. There is no priority, phase, or enable flag: order is purely the insertion order into `TickPipeline`.

### 5.2 `TickPipeline` (class)

```csharp
public sealed class TickPipeline
{
    private readonly List<ISimulationSystem> _systems = [];
    public TickPipeline AddSystem(ISimulationSystem system);
    public void Execute(World world, Tick tick);   // foreach system -> Execute
}
```

`src/CryBits.Simulation/Core/TickPipeline.cs:5-20`. `Execute` is a plain `foreach`; systems are never skipped, filtered, or reordered at runtime. A system throwing propagates to `TickDriver.MainAsync`, which logs and continues with the next tick (`src/CryBits.Host/Scheduling/TickDriver.cs:13-21`).

### 5.3 `World` (sealed partial class)

State container and mutation API. Relevant surface:

| Member | Signature | Role |
| --- | --- | --- |
| `Catalog` | `DefinitionCatalog Catalog { get; }` | Read-only definition lookup (`Items`, `Npcs`, `Shops`, `Classes`, `Maps`). |
| `MapDefs` | `Dictionary<Guid, Map> MapDefs` | Loaded map instances; absence means "map not loaded" to every system. |
| `SpatialGrid` | `ChunkGrid SpatialGrid` | Kept in sync by subscribing to `Position` added/changed/removed (`World.cs:26-34`). |
| `TickCount` | `long TickCount` | Current tick; every timer compares against it. |
| `Entities` | `EntityRegistry Entities` | Component storage. |
| `Events` | `WorldEvents Events` | *Component* observer bus (not `Tick.Events`). |
| `Dirty` | `DirtyTracking? Dirty` | Replication dirty set; `null` disables tracking. |
| `Set<T>` | `void Set<T>(EntityId, T)` | Writes component, marks dirty, raises Added/Changed (`World.Entity.cs:43-56`). |
| `Update<T>` | `void Update<T>(EntityId, Func<T,T>)` | Read-modify-write convenience (`World.Entity.cs:37-41`). |
| `Remove<T>` | `void Remove<T>(EntityId)` | Removes and raises Removed (`World.Entity.cs:58-68`). |
| `Destroy` | `void Destroy(EntityId)` | Raises Removed for all components, removes from grid, drops entity (`World.cs:49-55`). |
| `FindPlayer` | `EntityId? FindPlayer(string name)` | Linear scan of `PlayerTag` entities, case-sensitive name equality (`World.cs:36-47`). |
| `SpawnBuilder` | nested `SpawnBuilder` | Fluent create+set (`World.cs:63-78`). |

`World.Set` silently no-ops for dead entities (`World.Entity.cs:45`), which is what makes deferred `CommandBuffer` flushes safe after a destroy in the same tick.

### 5.4 `Tick`, `IntentBuffer`, `EventBuffer`

```csharp
public sealed record Tick(long TickNumber, IntentBuffer Intents, EventBuffer Events);
```

`src/CryBits.Simulation/Core/Tick.cs:6-9`. `IntentBuffer` is an append-only `List<Intent>` (`IntentBuffer.cs:3-12`); `EventBuffer` is an append-only `List<SimEvent>` (`EventBuffer.cs:3-15`). Neither is cleared by the systems — the whole `Tick` is replaced next tick (`WorldHost.cs:48`), so events and intents are strictly per-tick.

### 5.5 `CommandBuffer` (class)

```csharp
public sealed class CommandBuffer(World world)
{
    public EntityId Create();
    public void Set<T>(EntityId id, T component) where T : class;   // deferred
    public void Update<T>(EntityId id, Func<T,T> transform) where T : class;
    public void Remove<T>(EntityId id) where T : class;
    public void Remove(EntityId id, Type type);
    public void Destroy(EntityId id);
    public void Flush();   // executes queued actions in order, then clears
}
```

`src/CryBits.Simulation/Core/CommandBuffer.cs:3-47`. Used by `PathFollowSystem`, `GroundItemSystem`, `VitalsRegenSystem` only. All other systems mutate the world inline.

### 5.6 `WorldEvents` / `ComponentObserver<T>`

Component-level observer registry (`WorldEvents.cs:12-53`) with `On<T>().Entity(id).With<Tag>().OnAdded/OnChanged/OnRemoved`. Only one subscriber exists in the whole simulation: the spatial-grid setup in `World` constructor (`World.cs:26-34`). `ComponentAction` is `internal` (`WorldEvents.cs:5-10`); `Raise` is `internal` (`WorldEvents.cs:43`).

### 5.7 Spatial and spawning helpers used by systems

| Type | Key members | Role |
| --- | --- | --- |
| `ChunkGrid` | `FromPosition`, `Add/Move/Remove`, `GetEntities`, `GetNeighborhood`, static `IsTileBlocked(World,Guid,int,int)`, static `FindAt<T>(World,Guid,int,int)` | Chunk index + tile collision + "entity of type T on tile" lookup (`Spatial/ChunkGrid.cs`). |
| `Pathfinder` | `List<Direction>? FindPath(World, mapId, sx, sy, gx, gy, int maxRange = 20)` | A* on 4-neighbour grid; refuses blocked goal; `maxSteps = maxRange * maxRange` node expansion cap (`Spatial/Pathfinder.cs:8-64`). |
| `NpcSpawner` | `Spawn(World, Guid mapId, int npcIndex)` | Creates NPC entity with `NpcState`, `Position`, `Vitals`, `LevelComponent(1)`, `AttributesComponent`, `AttackCooldown`, `NpcTag`, `CollidableTag` (`Spawners/NpcSpawner.cs:13-41`). |
| `GroundItemSpawner` | `Spawn(World, mapId, x, y, itemDefId, amount, despawnTick)` | Creates `Position` + `GroundItem` + `GroundItemTag` entity; returns `null` if map not loaded (`Spawners/GroundItemSpawner.cs:9-22`). |
| `PlayerSpawner` | `Spawn(World, Character)` / `Spawn(World, name, Class, Gender, short)` | Creates the full player component set; computes `MaxHp`/`MaxMp` once via `VitalFormulas.MaxVital` (`Spawners/PlayerSpawner.cs:16-120`). |

### 5.8 Components (shapes)

| Component | Shape | MemoryPack id |
| --- | --- | --- |
| `Position` | `record(Guid MapId, int X, int Y, Direction Direction)` | 1 |
| `PlayerTag` | empty record | 2 |
| `NpcTag` | empty record | 3 |
| `Vitals` | `record(short Hp, short Mp, short MaxHp, short MaxMp)` | 4 |
| `LevelComponent` | `record(short Level, int Experience = 0, short Points = 0)`, computed `ExpNeeded` | 5 |
| `AttributesComponent` | `record(short[] Values)` — index by `Attribute` (Strength, Resistance, Intelligence, Agility, Vitality) | 6 |
| `PlayerAppearance` | `record(string Name, Guid ClassId, short TextureNum, Gender Gender)` | 7 |
| `InventoryState` | `record(ItemSlot[] Slots)`, `CountFreeSlots()` | 8 |
| `EquipmentState` | `record(Guid[] Slots)` — index by `Equipment` (Weapon, Armor, Helmet, Shield, Amulet) | 9 |
| `HotbarState` | `record(HotbarSlot[] Slots)` | 10 |
| `AttackCooldown` | `record(long NextAllowedTick = 0)` | 11 |
| `NpcState` | `record(int Index, Guid NpcDefId, EntityId? TargetId = null)` | 12 |
| `GroundItem` | `record(Guid ItemDefId, short Amount, long DespawnTick = -1)` | 13 |
| `GroundItemTag` | empty record | 14 |
| `ShopState` | `record(Guid? ShopId = null)` | 15 |
| `XpShareComponent` | `record(List<EntityId> Recipients)` | 16 |
| `MapLoadingTag` | empty record | 19 |
| `AttackHit` | `record(long? VictimId, int VictimTileX = 0, int VictimTileY = 0)` | 20 |
| `CollidableTag` | empty record | 21 |
| `PathFollow` | `record(List<Direction> Steps, int NextIndex = 0)` — **not** `[MemoryPackable]`, not registered | — |

Registration table: `src/CryBits.Simulation/ComponentTypes.cs:8-29`. Ids 17 and 18 are unused. `PathFollow` is server-only planning state and is never replicated.

## 6. Execution Model / Control Flow

### 6.1 Tick entry and buffer lifecycle

1. `TickDriver.MainAsync` fires a `PeriodicTimer` at `1000 / TicksPerSecond` = 50 ms (`src/CryBits.Host/Scheduling/TickDriver.cs:12`).
2. `WorldHost.Tick()` increments `Simulation.TickCount` (`WorldHost.cs:47`).
3. A fresh `Tick` is allocated with empty `IntentBuffer` and `EventBuffer` (`WorldHost.cs:48`).
4. `Transport.Poll()` drains network input into packet handlers (`WorldHost.cs:51`).
5. `IntentFunnel.Drain()` copies queued intents into `tick.Intents` (`WorldHost.cs:53-55`).
6. `Pipeline.Execute(Simulation, tick)` runs every system in fixed order (`WorldHost.cs:56`).
7. Events are not preserved: the next tick allocates a new `EventBuffer`, so anything not consumed in-tick is only visible to replication (`DeltaReplicator`, index 16) and to `EventFanout`.

```
Tick N
 ├─ IntentFunnel.Drain() ─────────────► tick.Intents
 ├─ 01 VitalsRegen ──────────────────┐
 ├─ 02 NpcBrain ──► enqueue Move/Attack intents
 ├─ 03 PathFollow ─► enqueue MoveIntents
 ├─ 04 Movement ◄── all MoveIntents ─┤ same tick
 ├─ 05 Combat ◄──── all AttackIntents┘
 ├─ 06 Aggro ◄──── CombatAttackEvent
 ├─ 07 Leveling ◄── XpAwarded / PlayerDied / NpcDied
 ├─ 08 Death ◄───── PlayerDied / NpcDied ──► LootDropped, PlayerWarped
 ├─ 09 Equipment ◄─ ItemUsedEvent(equip) ──► ItemEquipped, ItemTaken
 ├─ 10 Inventory ◄─ ItemTaken/Given/Equipped, ItemUsed(DirectUse)
 ├─ 11 GroundItem ◄ LootDropped
 ├─ 12 Hotbar ◄──── InventorySwapped ──► ItemUsed(DirectUse)
 ├─ 13 Shop ◄────── PlayerStartedMoving/PlayerWarped/NpcAttacked
 ├─ 14 Chat ◄────── ChatMessageIntent
 ├─ 15 NpcRespawn ◄ NpcDied
 └─ 16 DeltaReplicator (replication + event fanout, clears Dirty)
```

### 6.2 Pipeline order as built

Built by `HostPipelineBuilder.Build` (`src/CryBits.Host/HostPipelineBuilder.cs:17-37`). The builder is `internal static`; the only public entry is via DI wiring.

| # | System | Reads (components/defs) | Writes | Raises events |
| --- | --- | --- | --- | --- |
| 1 | `VitalsRegenSystem` | `Vitals`, `AttributesComponent` | `Vitals` | — |
| 2 | `NpcBrainSystem` | `NpcTag`, `NpcState`, `Position`, `PathFollow`, `Vitals`, `PlayerTag`, `Catalog.Npcs`, `SpatialGrid` | `NpcState.TargetId`, `Position.Direction`, `PathFollow`; enqueues intents | `ChatMessageEvent` (say-on-sight) |
| 3 | `PathFollowSystem` | `PathFollow` | `PathFollow`; enqueues `MoveIntent` | — |
| 4 | `MovementSystem` | `MoveIntent`, `Position`, `MapLoadingTag`, map tiles, `CollidableTag` | `Position` | `PlayerStartedMovingEvent` |
| 5 | `CombatSystem` | `AttackIntent`, `Position`, `ShopState`, `AttackCooldown`, `Vitals`, `AttributesComponent`, `EquipmentState`, `Catalog.Items`, `NpcState`, `Catalog.Npcs`, `Map.Moral` | `AttackHit`, `AttackCooldown`, `Vitals` | `CombatAttackEvent`, `ChatMessageEvent`, `NpcAttackedEvent`, `PlayerDiedEvent`, `NpcDiedEvent` |
| 6 | `AggroSystem` | `CombatAttackEvent`, `NpcState` | `NpcState.TargetId` | — |
| 7 | `LevelingSystem` | `AddPointIntent`, `XpShareIntent`, `XpAwardedEvent`, `PlayerDiedEvent`, `NpcDiedEvent`, `LevelComponent`, `AttributesComponent`, `XpShareComponent`, `Catalog.Npcs.Experience`, `Config.NumPoints` | `LevelComponent`, `AttributesComponent`, `XpShareComponent` | — |
| 8 | `DeathSystem` | `PlayerDiedEvent`, `NpcDiedEvent`, `PlayerTag`, `Vitals`, `Position`, `PlayerAppearance`, `Catalog.Classes`, `Catalog.Npcs` | `Vitals`, `Position`, `MapLoadingTag`, destroys NPC | `PlayerWarpedEvent`, `LootDroppedEvent` |
| 9 | `EquipmentSystem` | `EquipmentRemoveIntent`, `ItemUsedEvent`, `EquipmentState`, `AttributesComponent`, `Catalog.Items` | `EquipmentState`, `AttributesComponent` | `ItemEquippedEvent`, `ItemTakenEvent` |
| 10 | `InventorySystem` | `CollectItemIntent`, `DropItemIntent`, `InventoryUseIntent`, `InventorySwapIntent`, `TradeCommitIntent`, `ItemUsedEvent`, `ItemTakenEvent`, `ItemGivenEvent`, `ItemEquippedEvent`, `InventoryState`, `Position`, `LevelComponent`, `Vitals`, `PlayerAppearance`, `HotbarState`, `GroundItem`, `Catalog.Items` | `InventoryState`, `HotbarState`, `Vitals`; destroys ground-item entities | `InventorySwappedEvent`, `LootDroppedEvent`, `ChatMessageEvent`, `XpAwardedEvent`, `PlayerDiedEvent`, `ItemUsedEvent` |
| 11 | `GroundItemSystem` | `LootDroppedEvent`, `GroundItem` | creates/destroys ground-item entities | — |
| 12 | `HotbarSystem` | `HotbarAddIntent`, `HotbarSwapIntent`, `HotbarUseIntent`, `InventorySwappedEvent`, `HotbarState` | `HotbarState` | `ItemUsedEvent(DirectUse: true)` |
| 13 | `ShopSystem` | `ShopBuyIntent`, `ShopSellIntent`, `ShopCloseIntent`, `PlayerStartedMovingEvent`, `PlayerWarpedEvent`, `NpcAttackedEvent`, `ShopState`, `InventoryState`, `NpcState`, `Catalog.Shops`, `Catalog.Npcs` | `ShopState` | `ChatMessageEvent`, `ItemTakenEvent`, `ItemGivenEvent` |
| 14 | `ChatSystem` | `ChatMessageIntent`, `PlayerAppearance`, `Position`, `PlayerTag` | — | `ChatMessageEvent` |
| 15 | `NpcRespawnSystem` | `NpcDiedEvent`, `Catalog.Npcs.SpawnTime`, `MapDefs` | creates NPC entities (via `NpcSpawner`) | — |
| 16 | `DeltaReplicator` | `World.Dirty`, `tick.Events`, `Position`, sessions | clears `Dirty`; sends packets | — |

### 6.3 `VitalsRegenSystem`

#### Responsibility
Restores HP and MP for every entity that has a `Vitals` component, at a fixed 100-tick (5 s) interval, using `Vitality` (HP) and `Intelligence` (MP).

#### Pipeline position
Index 1, first system. Reads `AttributesComponent` values that were written by `EquipmentSystem` (index 9) or `LevelingSystem` (index 7) on a *previous* tick; nothing earlier in the same tick writes them.

#### Components / intents / events
- Reads: `Vitals`, `AttributesComponent` (optional).
- Writes: `Vitals` (through `CommandBuffer`).
- Intents: none. Events: none. Observers learn of changes through `DirtyTracking` replication.

#### Algorithm
1. If `tick.TickNumber - _lastRegenTick < RegenIntervalTicks` (100) return; otherwise set `_lastRegenTick = tick.TickNumber` (`VitalsRegenSystem.cs:16-17`).
2. Create `CommandBuffer` (`:19`).
3. For each `entity` in `world.Entities.All` (`:21`): skip if `!Has<Vitals>` (`:23`).
4. Read `attrs` (nullable) and copy `Hp`/`Mp` into `newHp`/`newMp` (`:25-29`).
5. For `v` in `0` (HP) and `1` (MP) (`:31`):
   - skip if `current >= max` (`:35`);
   - read `Vitality` / `Intelligence` from `attrs` or `0` (`:37-38`);
   - `regen = VitalFormulas.VitalRegeneration((Vital)v, max, vitality, intelligence)` (`:40`);
   - `current += regen`, clamp to `[.., max]` (`:41-42`).
6. If either value changed, enqueue `Set(entity, new Vitals(...))` (`:47-48`).
7. `commands.Flush()` (`:51`).

Regen amounts: HP `(maxHp / 20) + (vitality * 3 / 10)`; MP `(maxMp / 20) + (intelligence / 10)` (`Formulas/VitalFormulas.cs:27-35`).

#### Failure / skip
Throttle window; entity without `Vitals`; already at max. There is **no dead check** — a player at 0 HP is still regenerated (in practice `DeathSystem` restores full HP later in the same tick). Because `NpcSpawner` gives NPCs `Vitals`, NPCs regenerate too.

#### RNG / time / neighbours
No RNG, no wall clock, no neighbour lookup. Timer is tick-based and stored per system instance (`_lastRegenTick`, initial `0`, so the first regen fires at `TickNumber == 100`).

### 6.4 `NpcBrainSystem`

#### Responsibility
Two-hertz decision layer for NPCs: validate/clear the current target, optionally acquire a new one, pick a behaviour, and enqueue at most one intent per NPC per decision.

#### Pipeline position
Index 2. Must run before `MovementSystem` (4) and `CombatSystem` (5) so that the intents it enqueues are consumed in the same tick. Its target selection does not see `AggroSystem` (6) writes until the next tick.

#### Components / intents / events
- Reads: `NpcTag`, `NpcState`, `Position`, `PathFollow`, `Vitals`, `PlayerTag`, `Catalog.Npcs`, `SpatialGrid` (neighbourhood scan).
- Writes: `NpcState` (`TargetId`), `Position` (`Direction`, via `IdleBehavior`), `PathFollow` (via aggressive/flee behaviours).
- Enqueues: `MoveIntent`, `AttackIntent`.
- Raises: `ChatMessageEvent` for `SayMsg` on first sight (`:137-139`), addressed to the spotted player.

#### Algorithm
1. Throttle: return unless `TickNumber - _lastTick >= TicksPerSecond / 2` (10 ticks = 2 Hz); set `_lastTick = TickNumber` (`NpcBrainSystem.cs:23-24`).
2. For each entity with `NpcTag` and non-null `NpcState` (`:26-30`):
   - If it has an in-progress `PathFollow` and a live `TargetId`, skip it; otherwise remove the `PathFollow` (`:32-38`).
   - `UpdateTarget` (`:40`, body `:64-109`):
     a. If `Behaviour == AttackOnSight` and no target, `ScanForTarget` (`:72-73`).
     b. If a target exists and is alive: clear it when a player target changed map (`:80-85`), or when an NPC target is missing/on another map (`:86-92`); if the target is dead, clear (`:94-97`).
     c. If a target still exists, compute Euclidean distance with `Math.Sqrt` and clear the target when `Sight < distance` (`:100-108`).
   - Re-read `Catalog.Npcs` (skip if missing) (`:42-43`), `PickBehavior` (`:45`), and enqueue the intent if non-null (`:46-48`).
3. `PickBehavior` (`:52-62`): no target → `Wander` if `Movement == MoveRandomly`, else `Idle`; target present → `Flee` when `Hp * 100 <= MaxHp * FleeHealth`, else `Aggressive`.
4. `ScanForTarget` (`:111-153`): take the NPC's chunk, `GetNeighborhood` (radius 2) and iterate grid entities; filter same map (`:126`); compare squared distance against `Sight²` (`:128-132`); first player found becomes the target and triggers the say message (`:134-141`); otherwise, if `AttackNpc`, the first non-ally NPC becomes the target (`:143-151`).

#### Failure / skip
Throttle window; no `NpcTag`/`NpcState`; path in progress with a live target; `Catalog.Npcs` miss; behaviour returns `null`; scan finds nothing in the 5×5 chunk window.

#### RNG / time / neighbours
RNG comes from the process-wide `Random.Shared` inside behaviours, never seeded per world or tick: `IdleBehavior` turns on `Next(0,3) == 0` with a random direction `Next(0,4)` (`Behaviors/IdleBehavior.cs:14-17`); `WanderBehavior` moves on `Next(0,3) == 0` in a random direction (`Behaviors/WanderBehavior.cs:11-14`). Time is tick-based. Neighbour logic: chunk window radius 2; sight is Euclidean (`Math.Sqrt` at `:105`) while the scan uses squared distance — both compare against `Npc.Sight`.

### 6.5 `PathFollowSystem`

#### Responsibility
Turns the next `Direction` of a `PathFollow` component into a `MoveIntent` at 2 Hz and advances the cursor; removes the component when the path is exhausted.

#### Pipeline position
Index 3, immediately before `MovementSystem` (4), so the enqueued `MoveIntent` is applied in the same tick.

#### Components / intents / events
- Reads: `PathFollow`.
- Writes: `PathFollow` (`NextIndex`), removes `PathFollow`; enqueues `MoveIntent(entity, dir, Movement.Walking)`.
- No events.

#### Algorithm
1. Throttle to `TicksPerSecond / 2` (10 ticks) and stamp `_lastTick` (`PathFollowSystem.cs:15-16`).
2. Create `CommandBuffer` (`:18`).
3. For each entity with `PathFollow` (`:20-23`): if `IsComplete`, enqueue removal and continue (`:25-29`).
4. Otherwise read `Steps[NextIndex]`, enqueue `MoveIntent`, enqueue `PathFollow { NextIndex + 1 }` (`:31-33`).
5. `commands.Flush()` (`:36`).

#### Failure / skip
Throttle window; no component; complete path. The index advances regardless of whether `MovementSystem` accepts the step, so a blocked step is silently dropped from the path rather than retried.

#### RNG / time / neighbours
None; tick-based throttle only.

### 6.6 `MovementSystem`

#### Responsibility
Applies `MoveIntent`s: set facing, then attempt exactly one adjacent-tile step in the current facing direction with tile and entity collision.

#### Pipeline position
Index 4. Consumes `MoveIntent`s enqueued by clients (funnel) as well as by `NpcBrainSystem` (2) and `PathFollowSystem` (3). Writes `Position` that `CombatSystem` (5), `InventorySystem` (10, collect), `ShopSystem` (13, via event) and `ChatSystem` (14, map channel) read in the same tick.

#### Components / intents / events
- Reads: `MoveIntent`, `Position`, `MapLoadingTag`, map tile data (`ChunkGrid.IsTileBlocked`), `CollidableTag` (via `ChunkGrid.FindAt`).
- Writes: `Position` (`Direction`, then `X`/`Y`).
- Raises: `PlayerStartedMovingEvent` for entities with `PlayerTag` (`:53-54`).

#### Algorithm
For each `MoveIntent` (`MovementSystem.cs:15-20`):
1. `ChangeDirection` (`:23-31`): skip if dead (`:25`); skip if `Direction` outside `Up..Right` (`:27`); skip if `MapLoadingTag` (`:28`); else `Position.Direction = direction` (`:30`).
2. `Move` (`:33-55`): skip if dead or no `Position` (`:35-36`); compute target tile from current `Direction` (`:38-40`); skip if `Movement` outside `Walking..Moving` (`:42`); skip if `MapLoadingTag` (`:43`); skip if target tile blocked or map missing (`:45-46`); skip if any `CollidableTag` entity stands on the target tile (`:48-49`); otherwise write `X`, `Y`, `Direction` (`:51`) and emit `PlayerStartedMovingEvent` for players (`:53-54`).

#### Failure / skip
Dead entity; invalid enum value; `MapLoadingTag` present; blocked tile (also returned for an unloaded map — `ChunkGrid.cs:94-99`); occupied tile. Note there is no per-tick movement budget: N intents in one tick produce N steps (one tile each, in whatever facing results after each step).

#### RNG / time / neighbours
No RNG and no time source. Neighbour logic is a single 4-neighbour tile test (`:39-40`) plus a chunk-local `FindAt` scan (`ChunkGrid.cs:101-112`, which iterates a `HashSet`, so among multiple collidables the reported one is unspecified). Note that a `MoveIntent`'s `Direction` is applied to `Position` *before* the step, so the step always uses the intent's direction.

### 6.7 `CombatSystem`

#### Responsibility
Resolves `AttackIntent`s into melee damage against a targeted entity or the tile in front, enforces a global 15-tick attack cooldown, and publishes combat and death events plus a replication-only `AttackHit`.

#### Pipeline position
Index 5. Runs after movement so that positions/targeting reflect this tick's steps, and before `AggroSystem` (6) and `LevelingSystem` (7)/`DeathSystem` (8), which consume the events it raises.

#### Components / intents / events
- Reads: `AttackIntent`, `Position`, `MapDefs` (`Moral`), `ShopState`, `AttackCooldown`, `Vitals` (victim), `AttributesComponent` (attacker & victim), `EquipmentState` + `Catalog.Items.WeaponDamage`, `NpcState` + `Catalog.Npcs.Behaviour`.
- Writes: `AttackHit` (cleared for all entities at entry, set for the attacker), `AttackCooldown` (attacker), `Vitals` (victim HP).
- Raises: `CombatAttackEvent` (always on a resolved attack, `Hit` flag), `ChatMessageEvent`, `NpcAttackedEvent`, `PlayerDiedEvent`, `NpcDiedEvent`.

#### Algorithm
1. Remove `AttackHit` from every entity in the world (`CombatSystem.cs:22-23`).
2. For each `AttackIntent`, call `Attack` (`:25-27`).
3. `Attack` guards (`:32-40`): source alive; `Position` present; map in `MapDefs`; not in a shop (`ShopState.ShopId != null`); cooldown satisfied — `tick.TickNumber < cooldown.NextAllowedTick + AttackSpeedTicks` → return.
4. If `TargetId == null` (`:42-62`): compute the tile in front from `Position.Direction`; if that tile is blocked → `MissAttack` and return; else `FindAt<Vitals>` on that tile; if nobody → `MissAttack` and return.
5. Guard victim alive (`:64`).
6. If the victim is a player and the map `Moral == Pacific`, emit "This is a peaceful area." and return (`:66-71`).
7. If the victim is an NPC (`:73-86`): `Behaviour.Friendly` → return (no damage, no cooldown); `Behaviour.ShopKeeper` → emit `NpcAttackedEvent` and return.
8. `DealDamage` (`:91-133`):
   - guard both alive (`:93`); read attacker `Position`, victim `Vitals`, both `AttributesComponent` (`:94-97`);
   - set `AttackCooldown(NextAllowedTick: tick.TickNumber)` (`:99`);
   - `weaponDamage = equipped Weapon item's WeaponDamage, else 0` (`:141-147`);
   - `attackerDamage = BaseDamage(Strength, weaponDamage)`, `victimDefense = BaseDefense(Resistance)`, `netDamage = max(0, atk - def)` (`:101-106`);
   - emit `CombatAttackEvent(..., netDamage > 0)` (`:108-109`);
   - if `netDamage > 0` and `netDamage < victim.Hp`: subtract HP (`:114-117`);
   - if `netDamage >= victim.Hp`: HP is **not** written; emit `PlayerDiedEvent` for players or `NpcDiedEvent(mapId, npcDefId, npcIndex)` for NPCs instead (`:118-130`);
   - always set `AttackHit(victimId, victimX, victimY)` (or `AttackHit(null)` for a miss) (`:133`, `:136-139`).

#### Failure / skip
Dead or missing source; unloaded map; shopping; cooldown; blocked facing tile; nobody on facing tile; dead victim; pacific map PvP; friendly NPC; shopkeeper NPC; `netDamage == 0` (event with `Hit = false`, no HP change, but the cooldown *is* consumed). Misses, blocked tiles, peaceful-area denials, friendly-NPC denials and shopkeeper redirects do **not** consume the cooldown, because only `DealDamage` stamps it (`:99`).

#### RNG / time / neighbours
No RNG; no hit chance, crit, evade, range, or line-of-sight. Timing uses `TickNumber` only. Neighbour logic is exactly one tile (`:45-55`); `FindAt<Vitals>` scans whichever chunk contains the tile, so if several entities occupy the tile the chosen victim is unspecified (entities are prevented from stacking by `CollidableTag`, NPCs and players both carry it).

### 6.8 `AggroSystem`

#### Responsibility
Retaliates: if an NPC is hit and has no target, it targets its attacker.

#### Pipeline position
Index 6, immediately after `CombatSystem` (5) which produces `CombatAttackEvent`. Its `NpcState.TargetId` write is only read by `NpcBrainSystem` (2) on the **next** tick, and by `AggressiveBehavior` when that brain runs.

#### Components / intents / events
- Reads: `tick.Events` (`CombatAttackEvent`), `NpcState`.
- Writes: `NpcState.TargetId`.
- No intents, no events.

#### Algorithm
1. For each event in `tick.Events.Events` (`AggroSystem.cs:11`): keep only `CombatAttackEvent { Hit: true }` with a non-null `VictimId` (`:13-14`).
2. If the victim has an `NpcState` and `TargetId == null`, set `TargetId = AttackerId` (`:16-21`).

#### Failure / skip
Non-hit events; no victim id; victim is not an NPC; NPC already has a target (no retarget/aggro table).

#### RNG / time / neighbours
None.

### 6.9 `LevelingSystem`

#### Responsibility
Applies XP awards, evaluates level-ups, spends attribute points, and performs party XP distribution (which the host pushes into the world as `XpShareComponent`).

#### Pipeline position
Index 7: after `CombatSystem` (5) so `PlayerDiedEvent`/`NpcDiedEvent` XP are settled in the same tick, before `DeathSystem` (8) which resets the dead player's state. Note `XpAwardedEvent` emitted by `InventorySystem` (10) is therefore only processed on the next tick.

#### Components / intents / events
- Reads: `AddPointIntent`, `XpShareIntent`, `XpAwardedEvent`, `PlayerDiedEvent`, `NpcDiedEvent`, `LevelComponent`, `AttributesComponent`, `XpShareComponent`, `Catalog.Npcs.Experience`, `Globals.Config.NumPoints`.
- Writes: `LevelComponent`, `AttributesComponent`, `XpShareComponent` (set/remove).
- Raises: none.

#### Algorithm
1. Intents (`LevelingSystem.cs:15-26`): `AddPointIntent` → `AddPoint`; `XpShareIntent` → remove `XpShareComponent` when the recipient list is null/empty, else set it to the new list.
2. Events (`:28-61`):
   - `XpAwardedEvent` on a player → `GiveExperience(amount)` (`:30-32`).
   - `PlayerDiedEvent` (`:34-51`): if the killer is a player and the victim is a player, killer gains `victimExperience / 10` (integer, only when `> 0`), then the victim's experience is set to `victimExperience / 10`. Both values are read from the pre-update record.
   - `NpcDiedEvent` with a player killer → `GiveExperience(Catalog.Npcs[NpcDefId].Experience)` when `> 0` (`:53-60`).
3. `AddPoint` (`:64-76`): require alive, `Points > 0`; increment `attrs.Values[attributeNum]` by 1; decrement `Points` by 1. No bounds check on `attributeNum`; no `MaxHp`/`MaxMp` recomputation.
4. `GiveExperience` (`:78-93`): if the entity has an `XpShareComponent` with recipients and `value > 0`, call `PartySplitXp`; otherwise add `value` to `Experience`. Clamp negative experience to 0, then `CheckLevelUp`.
5. `CheckLevelUp` (`:95-118`): `expNeeded = 50 * level * (level + 1)`; while `newExp >= expNeeded`: `newLevel++`, `newPoints += Config.NumPoints` (default 3), `newExp -= expNeeded`, recompute `expNeeded` for the new level. Write a single `LevelComponent`.
6. `PartySplitXp` (`:120-153`): for each recipient, weight `1 / k^min(15, |levelDiff|)` with `k` = 1.15 (<3), 1.55 (<6), 1.85 (<10), 2.3 (else) (`Formulas/LevelingFormulas.cs:20-29`); if the weight sum `> 1`, normalise; give `(int)(value / 2 * weight)` to each recipient through `GiveExperience`; then give the killer `value - sum(given)` and re-run `CheckLevelUp` (`:151-152`).

#### Failure / skip
Dead entity; no `LevelComponent`; `Points <= 0`; not enough experience to level; non-player XP recipients; zero XP; `diffSum` normalisation only when `> 1`; dead party members are skipped in the weight loop (`:133`).

#### RNG / time / neighbours
No RNG, no time, no neighbour logic.

#### Recursion note (factual)
`GiveExperience` re-enters `PartySplitXp` whenever the *recipient* also carries an `XpShareComponent`. Since `PartyService` sets `XpShareComponent` on every party member with the other members as recipients (`PartyService.cs:147-155`), handing XP to a member re-splits `value / 2` among that member's own recipients, recursing until integer division yields 0.

### 6.10 `DeathSystem`

#### Responsibility
Resolves player death into a full heal plus warp to the class spawn point, and NPC death into loot rolls plus entity destruction.

#### Pipeline position
Index 8: after `LevelingSystem` (7), so XP penalties/rewards are already applied, and before `GroundItemSystem` (11) so loot spawned here exists in the same tick.

#### Components / intents / events
- Reads: `tick.Events` (`PlayerDiedEvent`, `NpcDiedEvent`), `PlayerTag`, `NpcTag`, `Vitals`, `Position`, `PlayerAppearance`, `Catalog.Classes`, `Catalog.Npcs`.
- Writes: `Vitals` (full restore), `Position` (class spawn), `MapLoadingTag`, destroys the NPC entity.
- Raises: `PlayerWarpedEvent`, `LootDroppedEvent`.

#### Algorithm
1. Snapshot `count = events.Count` at entry and iterate only those indices (`DeathSystem.cs:14-23`), so events emitted during handling are not processed by this system this tick.
2. `PlayerDiedEvent` → `HandlePlayerDeath` (`:26-50`):
   - require `PlayerTag`, alive entity, existing `Vitals`/`Position`/`PlayerAppearance`, resolvable class (`:28-35`);
   - `Vitals(Hp: MaxHp, Mp: MaxMp, ...)` (`:37-38`);
   - remember `oldMapId`, set `Position` to `(SpawnDirection, SpawnMapId, SpawnX, SpawnY)` (`:40-44`);
   - if the map changed, set `MapLoadingTag` (`:46-47`);
   - emit `PlayerWarpedEvent(oldMapId, newMapId, NeedsMapData: true)` (`:49`).
3. `NpcDiedEvent` → `HandleNpcDeath` (`:52-68`): require alive; read `Position`; resolve `Catalog.Npcs[NpcDefId]`; for each drop with `ItemId != Guid.Empty`, roll `Random.Shared.Next(1, 99) <= Chance` and emit `LootDroppedEvent` with `DespawnTick = TickNumber + GroundItemDespawnTicks` (6000) (`:58-65`); then `world.Destroy(entity)` (`:67`).

#### Failure / skip
Missing `PlayerTag`; entity already gone; missing class or NPC definition; drop entries with empty item id. Player death never drops equipment, never loses items, and never applies a respawn delay or invulnerability window.

#### RNG / time / neighbours
`Random.Shared.Next(1, 99)` per drop entry — inclusive of 1, exclusive of 99, i.e. 98 possible values, so a `Chance` of 99 or 100 never drops. `DespawnTick` is tick-based. No neighbour logic.

#### `MapLoadingTag` lifetime (factual)
`DeathSystem` sets `MapLoadingTag` on cross-map death. No simulation system removes it; it is removed only in the host (`CharacterService.Join` at `src/CryBits.Host/Services/CharacterService.cs:270` and `ContentService.RequestMap` at `src/CryBits.Host/Services/ContentService.cs:135`). While present, `MovementSystem` blocks all direction changes and steps (`MovementSystem.cs:28`, `:43`).

### 6.11 `EquipmentSystem`

#### Responsibility
Applies and reverses equipment stat deltas and updates `EquipmentState`, converting an inventory `ItemUsedEvent` for an equipment item into an equip.

#### Pipeline position
Index 9, before `InventorySystem` (10): the `ItemTakenEvent` it raises for the equipped item is consumed by `InventorySystem` in the same tick. Its `AttributesComponent` write is read by `CombatSystem` (5) and `VitalsRegenSystem` (1) on the next tick.

#### Components / intents / events
- Reads: `EquipmentRemoveIntent`, `ItemUsedEvent`, `EquipmentState`, `AttributesComponent`, `Catalog.Items`.
- Writes: `EquipmentState`, `AttributesComponent`.
- Raises: `ItemEquippedEvent` (equip and unequip), `ItemTakenEvent` (equip only).

#### Algorithm
1. For each `EquipmentRemoveIntent`, call `Unequip(source, slot)` (`EquipmentSystem.cs:15-17`).
2. For each `ItemUsedEvent` (`:19-28`): require `PlayerTag` (`:23`); look up the item by `use.ItemId`; ignore unless `Type == Equipment` (`:24-25`); `Equip` (`:26`); emit `ItemTakenEvent(player, (byte)use.SlotIndex, 1)` (`:27`).
3. `Equip` (`:31-54`): read `equip` and `attrs`; `oldItemId = equip.Slots[item.EquipType]`; clone slots and set the new id (`:37-41`); clone attributes, add `item.EquipAttribute[i]` for all `Attribute.Count` (5) entries, subtract the old item's values when an old item exists (`:43-48`); write both components (`:50-51`); emit `ItemEquippedEvent(equipSlot, newId, oldId)` (`:53`).
4. `Unequip` (`:56-78`): require alive, non-empty slot, resolvable item, `Bind != Equip` (`:58-65`); subtract the item's attributes (`:67-69`); clear the slot (`:71-72`); write both components; emit `ItemEquippedEvent(equipSlot, null, oldId)` (`:77`).

#### Failure / skip
Entity dead/absent; event source is not a player; item id unknown (`Guid.Empty` from a hotbar use) or not `ItemType.Equipment`; unequip of an empty slot; bound-on-equip items; unknown item definition. `Equip` performs no level/class check (those live in `InventorySystem.UseItem`) and does not verify the item actually occupies `use.SlotIndex`; it removes one unit from that slot via `ItemTakenEvent`.

#### RNG / time / neighbours
None.

#### Hotbar interaction (factual)
`HotbarSystem` emits `ItemUsedEvent` with `ItemId = Guid.Empty` and `DirectUse = true` (`HotbarSystem.cs:65`). `EquipmentSystem` looks the item up by `use.ItemId` and therefore ignores it (`EquipmentSystem.cs:24-25`); equipment cannot be equipped directly from a hotbar slot.

### 6.12 `InventorySystem`

#### Responsibility
Owns every inventory mutation: collecting ground items, dropping, using, swapping, the `GiveItem`/`TakeItem` primitives, and the authoritative item exchange for a completed trade. Also handles a small set of self-emitted inventory events.

#### Pipeline position
Index 10. Runs after `EquipmentSystem` (9) so equip/unequip events are applied the same tick, and before `GroundItemSystem` (11) so drops spawn the same tick and `HotbarSystem` (12) so swaps stay consistent. Events it raises for `EquipmentSystem`, `LevelingSystem` or itself implicitly (shop transfers, hotbar use) are processed next tick.

#### Components / intents / events
- Reads: `CollectItemIntent`, `DropItemIntent`, `InventoryUseIntent`, `InventorySwapIntent`, `TradeCommitIntent`; `ItemUsedEvent` (`DirectUse`), `ItemTakenEvent`, `ItemGivenEvent`, `ItemEquippedEvent`; `InventoryState`, `HotbarState`, `Position`, `LevelComponent`, `Vitals`, `PlayerAppearance`, `GroundItem`, `Catalog.Items`.
- Writes: `InventoryState`, `HotbarState` (inside `TakeItem`), `Vitals` (potion), destroys ground-item entities.
- Raises: `InventorySwappedEvent`, `LootDroppedEvent`, `ChatMessageEvent`, `XpAwardedEvent`, `PlayerDiedEvent`, `ItemUsedEvent` (equipment branch only).

#### Algorithm
1. Intent dispatch (`InventorySystem.cs:19-85`):
   - `CollectItemIntent` → `CollectItem` (`:22-24`).
   - `DropItemIntent` → validate slot bounds (`:28`), `DropItem` (`:29`).
   - `InventoryUseIntent` → validate slot bounds (`:35`), `UseItem` (`:36`).
   - `InventorySwapIntent` → requires inventory and non-empty `SlotOld`, distinct slots (`:41-43`); clone slots, swap the two entries, write `InventoryState`, emit `InventorySwappedEvent` (`:44-49`). `SlotOld`/`SlotNew` are **not** bounds-checked.
   - `TradeCommitIntent` → both entities alive and both inventories present (`:54-58`); for each `SourceItems` entry resolve the item definition, `TakeItem` from source and `GiveItem` to partner (`:62-70`); then the mirror for `PartnerItems` (`:73-81`). No currency, no validation that the offered items still exist, no event emitted.
2. Event dispatch (`:87-125`):
   - `ItemUsedEvent { DirectUse: true }` → re-enter `UseItem` with the inventory's item in `SlotIndex` (`:91-97`). This is the path used by hotbar use.
   - `ItemTakenEvent` → `TakeItem(entity, SlotIndex, Amount)` (`:98-104`).
   - `ItemGivenEvent` → resolve item, `GiveItem` (`:105-111`).
   - `ItemEquippedEvent` with `OldItemId` → give the old item back; if no space, emit `LootDroppedEvent` at the player's tile with the standard despawn delay (`:112-124`).
3. `GiveItem` (`:128-159`): require item and inventory; scan every slot recording the **last** matching id (`stackSlot`) and the **first** empty slot (`emptySlot`); return `false` if `emptySlot == null` (`:145`) — i.e. stacking also requires a free slot; `amount == 0` becomes 1 (`:146`); clone slots; if stacking an identical `Stackable` item, add to the stack, else place `new ItemSlot(item.Id, item.Stackable ? amount : (byte)1)` in the empty slot (`:149-155`); write and return `true`.
4. `TakeItem` (`:161-192`): require alive; read `HotbarState` (optional) and `InventoryState`; `amount <= 0` becomes 1 (`:167`); if `amount == slot.Amount`, clear the slot and clear the **first** hotbar entry referencing that slot, writing `HotbarState` inside the loop and breaking (`:170-185`); else decrement (`:186-189`); write inventory.
5. `DropItem` (`:194-209`): require alive, non-empty slot, resolvable item, `Bind != Pickup` (`:200-202`); clamp `amount` to the slot amount (`:204`); emit `LootDroppedEvent(mapId, x, y, itemId, amount, tick + 6000)` (`:206-207`); `TakeItem` the same amount (`:208`).
6. `UseItem` (`:211-267`): require alive and non-null `LevelComponent`/`Vitals`/`PlayerAppearance` (null-forgiving, `:214-216`); resolve item; reject `level.Level < item.ReqLevel` and class mismatch with a white chat message (`:221-233`); `Equipment` → emit `ItemUsedEvent(..., DirectUse: false)` (`:235-238`); `Potion` → emit `XpAwardedEvent(PotionExperience)` (`:242`), for HP then MP add `PotionVital[i]`, clamp to `[0, max]`, tracking `hadEffect` when the vital was below max and the delta is non-zero (`:244-258`); write `Vitals` (`:260`); if `newHp == 0` emit `PlayerDiedEvent(source: null)` (`:262-263`); consume one unit only if `PotionExperience > 0 || hadEffect` (`:265`).
7. `CollectItem` (`:269-284`): read `Position`; `FindAt<GroundItem>` on the exact tile (`:274`); require a live ground entity and resolvable item (`:277-280`); `GiveItem`; destroy the ground entity only on success (`:282-283`).

#### Failure / skip
Every branch guards for dead/missing entities and empty slots as cited; additionally: swap indices unchecked; hotbar slot indices unchecked in `HotbarSystem` but inventory slot validated before `UseItem`; `GiveItem` fails when the inventory has no empty slot (even for stacking); drop is refused for `BindOn.Pickup`; potion is not consumed when it has no effect and grants no XP.

#### RNG / time / neighbours
No RNG, no time source. Neighbour logic only in `CollectItem`: the player's own tile must contain a `GroundItem` (no pickup radius).

### 6.13 `GroundItemSystem`

#### Responsibility
Materialises loot into world entities and expires ground items when their despawn tick is reached.

#### Pipeline position
Index 11: after `InventorySystem` (10) and `DeathSystem` (8), so drops produced this tick are spawned this tick; before `HotbarSystem`/`ShopSystem` which do not touch ground items.

#### Components / intents / events
- Reads: `tick.Events` (`LootDroppedEvent`), `GroundItem`.
- Writes: creates entities (`Position`, `GroundItem`, `GroundItemTag` via `GroundItemSpawner`), destroys expired ones.
- No intents, no events.

#### Algorithm
1. Create `CommandBuffer` (`GroundItemSystem.cs:12`).
2. For each `LootDroppedEvent`, call `GroundItemSpawner.Spawn(mapId, x, y, itemId, amount, despawnTick)` (`:14-18`); the spawner silently returns `null` when the map is not loaded (`Spawners/GroundItemSpawner.cs:12-13`).
3. For every entity with `GroundItem` and `DespawnTick >= 0`, enqueue destroy when `tick.TickNumber >= DespawnTick` (`:20-27`). `DespawnTick == -1` means permanent.
4. `commands.Flush()` (`:29`).

#### Failure / skip
Map not in `MapDefs` (loot lost); `DespawnTick < 0` (never expires).

#### RNG / time / neighbours
No RNG. Time is `TickNumber` vs `DespawnTick`; the default loot lifetime is 6000 ticks (5 minutes).

### 6.14 `HotbarSystem`

#### Responsibility
Maintains hotbar slot assignments, performs hotbar swaps, translates a hotbar use into an `ItemUsedEvent`, and re-points hotbar item references after an inventory swap.

#### Pipeline position
Index 12. It runs *after* `InventorySystem` (10), so a `HotbarUseIntent` produces an `ItemUsedEvent(DirectUse: true)` that neither `InventorySystem` nor `EquipmentSystem` (9) can see until the next tick. Conversely, `InventorySwappedEvent` from index 10 is consumed here in the same tick.

#### Components / intents / events
- Reads: `HotbarAddIntent`, `HotbarSwapIntent`, `HotbarUseIntent`, `InventorySwappedEvent`, `HotbarState`.
- Writes: `HotbarState`.
- Raises: `ItemUsedEvent` (`DirectUse: true`, `ItemId = Guid.Empty`, inventory `SlotIndex` from the hotbar entry).

#### Algorithm
1. Intent dispatch (`HotbarSystem.cs:14-26`): `HotbarAddIntent` → `Add`; `HotbarSwapIntent` → `Change`; `HotbarUseIntent` → `Use`.
2. `Add` (`:34-44`): require alive; require `hotbarSlot < Slots.Length` (`:39`); clone and assign `new HotbarSlot(type, slot)` (`:41-43`).
3. `Change` (`:46-54`): require alive; swap two slots (no bounds checks) and write.
4. `Use` (`:56-68`): require alive; switch on `Slots[hotbarSlot].Type` (no bounds checks); for `SlotType.Item`, emit `ItemUsedEvent(entity, invSlot, Guid.Empty, true)` (`:63-66`).
5. Event pass (`:28-31`): for every `InventorySwappedEvent`, `SyncInventorySwap` (`:70-88`) finds the **first** hotbar entry whose `Type == Item && Slot == slotOld` and rewrites its `Slot` to `slotNew`; no-op when none matches.

#### Failure / skip
Dead entity; hotbar slot out of range on `Add` only; no item mapping found; `SlotType.None` does nothing on use.

#### RNG / time / neighbours
None.

### 6.15 `ShopSystem`

#### Responsibility
Opens a shop when a shopkeeper NPC is attacked, and settles buy/sell/close intents by emitting item-transfer and chat events.

#### Pipeline position
Index 13. It emits `ItemTakenEvent`/`ItemGivenEvent` after `InventorySystem` (10) has already run, so purchases and sales mutate the inventory on the **next** tick. It reads `InventoryState` written by index 10 in the same tick. `ShopState`, which it writes, is read by `CombatSystem` (5) on the next tick to block attacking while shopping.

#### Components / intents / events
- Reads: `ShopBuyIntent`, `ShopSellIntent`, `ShopCloseIntent`; `PlayerStartedMovingEvent`, `PlayerWarpedEvent`, `NpcAttackedEvent`; `ShopState`, `InventoryState`, `PlayerTag`, `NpcTag`, `NpcState`, `Catalog.Shops`, `Catalog.Npcs`.
- Writes: `ShopState`.
- Raises: `ChatMessageEvent`, `ItemTakenEvent`, `ItemGivenEvent`.

#### Algorithm
1. Intent dispatch (`ShopSystem.cs:16-22`): `ShopBuyIntent` → `Buy`; `ShopSellIntent` → `Sell`; `ShopCloseIntent` → `Leave`.
2. Event pass (`:24-52`): `PlayerStartedMovingEvent` and `PlayerWarpedEvent` → `Leave` the player (`:27-36`); `NpcAttackedEvent` → if the NPC is alive, is a `ShopKeeper` and has a resolvable shop, `Open` it for the attacker (`:37-51`).
3. `Open` sets `ShopState(shop.Id)`; `Leave` removes `ShopState` (`:55-63`).
4. `Buy` (`:65-105`): require alive, `ShopState.ShopId`, inventory, resolvable shop (`:67-72`); index `shop.Sold[shopSoldIndex]` unchecked (`:73`); require non-empty `CurrencyId` (`:75`); find the first inventory slot holding currency (`:77-83`); reject when the slot is missing or holds fewer than `Price` (`:85-90`); reject when the inventory has zero free slots **and** the currency stack is larger than the price (`:92-97`); emit `ItemTakenEvent(currencySlot, Price)`, `ItemGivenEvent(shopSold.ItemId, shopSold.Amount)`, and `"You bought {Price}x {item}"` in green (`:101-104`).
5. `Sell` (`:107-141`): require alive, `ShopState.ShopId`, inventory, resolvable shop (`:109-115`); clamp `amount` to the slot amount (`:117`); `shop.FindBought(itemId)` (`:118`) — implemented as `Bought.First(...)` (`Definitions/Shops/Shop.cs:19`), so a missing entry throws rather than returning `null`; the following null check (`:120-125`) is therefore unreachable for a missing item; free-slot check (`:127-132`); emit green chat with `buy.Price * amount`, `ItemTakenEvent(amount)`, `ItemGivenEvent(CurrencyId, buy.Price * amount)` (`:137-140`).

#### Failure / skip
Dead entity; no open shop; shop or item not in catalog; empty currency id; insufficient currency; no bag space under the stated condition; movement or warp closes the shop; attacking a shopkeeper opens it. Prices come only from `ShopItem.Price` — no reputation, markup, stock limits or restock timers.

#### RNG / time / neighbours
None.

#### Settlement timing (factual)
Because `ItemTakenEvent`/`ItemGivenEvent` are raised at index 13 and consumed by `InventorySystem` at index 10, buy/sell settlement is applied one tick after the intent. Chat feedback is emitted immediately in the same tick, and the free-slot precheck is evaluated against the pre-settlement inventory.

### 6.16 `ChatSystem`

#### Responsibility
Validates and routes chat text to recipient sets for the four `Message` channels.

#### Pipeline position
Index 14, last gameplay system: it observes post-movement, post-combat state (map membership, positions) for the same tick.

#### Components / intents / events
- Reads: `ChatMessageIntent`, `PlayerAppearance`, `Position`, `PlayerTag`.
- Writes: nothing.
- Raises: `ChatMessageEvent` (one per recipient, plus a sender echo for private messages).

#### Algorithm
For each `ChatMessageIntent` (`ChatSystem.cs:14-16`):
1. Reject text containing any character `< 32` or `> 126` (`:18-19`).
2. Reject dead senders (`:21`); require `PlayerAppearance` (`:23-24`).
3. Format `"{Name}: {Text}"` (`:26`).
4. `Message.Global` → one event per entity with `PlayerTag` (`:30-37`).
5. `Message.Map` → require sender `Position`; one event per player whose `Position.MapId` equals the sender's (`:39-51`).
6. `Message.Private` → require `Addressee`; resolve via `World.FindPlayer` (exact, case-sensitive) (`:53-56`); emit `"To {name}: …"` to the sender and `"From {senderName}: …"` to the target (`:58-61`).
7. `Message.Local` → one event to the sender only (`:64-67`).

All messages use `ChatColors.White` (`Definitions/Utils/ChatColors.cs:7`).

#### Failure / skip
Non-printable input; dead sender; missing appearance; no addressee; no sender position (map channel); addressee not found. `Local` performs no proximity broadcast.

#### RNG / time / neighbours
No RNG or time. `Map` compares map ids only; `Local` has no radius despite the name.

### 6.17 `NpcRespawnSystem`

#### Responsibility
Tracks NPCs that died and respawns them at their map's spawn entry after the definition's `SpawnTime`.

#### Pipeline position
Index 15, after `DeathSystem` (8) destroyed the NPC, and after `NpcBrainSystem` (2) has already run for this tick.

#### Components / intents / events
- Reads: `NpcDiedEvent`, `Catalog.Npcs.SpawnTime`, `MapDefs`.
- Writes: creates NPC entities via `NpcSpawner.Spawn`.
- No intents, no events.

#### Algorithm
1. For each `NpcDiedEvent` (`NpcRespawnSystem.cs:17-27`): resolve the definition; append `Entry(MapId, NpcIndex, TickNumber + SpawnTime * TicksPerSecond)` to the private `_pendingRespawns` list (`:24-26`).
2. Iterate `_pendingRespawns` backwards (`:29-42`): skip entries whose `RespawnTick` is in the future; if the map is no longer in `MapDefs`, drop the entry (`:34-38`); otherwise `NpcSpawner.Spawn(mapId, npcIndex)` and remove the entry (`:40-41`).

#### Failure / skip
Unknown NPC definition (no entry added); map not loaded at respawn time (entry discarded, NPC permanently lost for the session); future respawn tick.

#### RNG / time / neighbours
No RNG. Timing is tick-based with `SpawnTime` (byte, seconds) × 20. Spawn position may be random: `NpcSpawner.FindSpawnPosition` uses `Random.Shared.Next(candidates.Count)` over all free tiles of the map when `MapNpc.Spawn == false` (`Spawners/NpcSpawner.cs:43-66`). The pending list is in-memory only; a process restart loses all pending respawns. Initial NPCs are spawned at startup by `WorldInitializer.Initialize` (`src/CryBits.Host/Core/WorldInitializer.cs:7-17`).

### 6.18 Pipeline tail: `DeltaReplicator` (context only)

Index 16 (`HostPipelineBuilder.cs:35`), implemented in `CryBits.Host` (`src/CryBits.Host/Replication/DeltaReplicator.cs:13-33`). It returns immediately when nothing is dirty and no events exist; otherwise encodes per-observer deltas, fans out `PlayerWarpedEvent` (map data) and `ChatMessageEvent` (chat packets), then clears `World.Dirty`. It is the only system that reads `Tick.Events` without mutating world state.

## 7. Data Model

All gameplay state is in-memory ECS components; nothing in `Systems` persists or serialises by itself. Persistence is host-side: `CharacterService.WriteCharacterSave` copies `Position`, `PlayerAppearance`, `LevelComponent`, `AttributesComponent`, `Vitals`, `InventoryState`, `EquipmentState`, `HotbarState` into the SQLite `Character` record (`src/CryBits.Host/Services/CharacterService.cs:173-243`).

| Component | Mutated by systems | Consumed by systems | Replicated |
| --- | --- | --- | --- |
| `Position` | 2 (direction), 4, 8 | 2, 4, 5, 8, 10, 13, 14, grid | yes (1) |
| `Vitals` | 1, 5, 8, 10 | 1, 2, 5, 8 | yes (4) |
| `AttributesComponent` | 7, 9 | 1, 5, 7, 9 | yes (6) |
| `LevelComponent` | 7 | 7, 10 | yes (5) |
| `InventoryState` | 10 | 10, 13 | yes (8) |
| `EquipmentState` | 9 | 5, 9 | yes (9) |
| `HotbarState` | 10, 12 | 10, 12 | yes (10) |
| `AttackCooldown` | 5 | 5 | yes (11) |
| `AttackHit` | 5 | client only | yes (20) |
| `NpcState` | 2, 6 | 2, 5, 13 | yes (12) |
| `GroundItem` | 11 (creation) | 10, 11 | yes (13) |
| `ShopState` | 13 | 5, 13 | yes (15) |
| `XpShareComponent` | 7 | 7 | yes (16) |
| `MapLoadingTag` | 8 | 4 | yes (19) |
| `PlayerTag` / `NpcTag` / `CollidableTag` / `GroundItemTag` | spawned only | filters everywhere | yes (2/3/21/14) |
| `PathFollow` | 2, 3 | 2, 3 | **no** (server-only) |

Invariants that hold across systems:
- All components are immutable records; mutation is a whole-value replacement, and `Position` changes drive `ChunkGrid` updates through `WorldEvents` (`World.cs:26-34`).
- Player entities always have `Position`, `PlayerTag`, `PlayerAppearance`, `LevelComponent`, `AttributesComponent`, `Vitals`, `InventoryState`, `EquipmentState`, `HotbarState`, `AttackCooldown`, `CollidableTag` (`PlayerSpawner.cs:30-70`).
- NPC entities always have `NpcState`, `Position`, `Vitals`, `LevelComponent(Level:1)`, `AttributesComponent`, `AttackCooldown`, `NpcTag`, `CollidableTag` (`NpcSpawner.cs:26-38`). NPCs have no `InventoryState`/`EquipmentState`, which is why `GiveItem`/`GetWeaponDamage` naturally return 0/false for them.
- `EntityRegistry.Destroy` records removal version `0` rather than the current tick (`EntityRegistry.cs:32`) and destroys all components of the entity.

## 8. Contracts & Boundaries

Public surface other code depends on:

| Member | Visibility | Notes |
| --- | --- | --- |
| `ISimulationSystem` | public | Only contract the host implements against. |
| `TickPipeline.AddSystem/Execute` | public | No remove/insert/query API; order fixed at build time. |
| `World` and its partials | public | Host and client both construct `World`. |
| `Tick`, `IntentBuffer`, `EventBuffer` | public | `Tick` is a `record`; buffers expose `IReadOnlyList`. |
| `CommandBuffer` | public | `Flush` is explicit; no auto-flush. |
| All gameplay systems | public sealed | Constructible by any consumer; none take constructor dependencies. |
| `SimulationConstants` | public static | Tick/interval constants, imported `using static` by four systems. |
| `CombatFormulas`, `LevelingFormulas`, `VitalFormulas` | public static | Pure functions, no state. |
| `ChunkGrid`, `Pathfinder`, spawners | public | Used by Host replication and services too. |
| `WorldEvents.Raise`, `ComponentAction` | internal | Only `World` can raise component events. |
| `HostPipelineBuilder` | internal | Non-public ordering authority (`src/CryBits.Host/HostPipelineBuilder.cs:15`). |

Cross-project coupling: `CryBits.Simulation` imports `CryBits.Definitions` (catalog records, enums, `Globals.Config`, `ChatColors`) and `CryBits.Protocol` (`ComponentTypeRegistry` in `ComponentTypes.cs:1`). Components store `Definitions` types (`Guid`, `Direction`, `ItemSlot`, `HotbarSlot`) and `Simulation.Core.EntityId`, which is `[MemoryPackable]` (`EntityId.cs:5-6`). No `Host`, `Client`, transport or persistence type appears in any system signature.

Intent/event contracts are type-based, with no handler registration: a system finds "its" intents by `is` pattern matching over `tick.Intents.All`. Adding a new intent type requires no change to `IntentBuffer` or `TickPipeline`.

## 9. Configuration & Tunables

### 9.1 Declared constants

| Setting | Location | Value | Effect |
| --- | --- | --- | --- |
| `TicksPerSecond` | `SimulationConstants.cs:5` | 20 | Tick rate used by `TickDriver` (50 ms) and as the unit for all other timers. |
| `AttackSpeedTicks` | `SimulationConstants.cs:6` | 15 | Melee cooldown (750 ms). |
| `RegenIntervalTicks` | `SimulationConstants.cs:7` | 100 | 5 s between regeneration passes. |
| `GroundItemDespawnTicks` | `SimulationConstants.cs:8` | `20 * 300` = 6000 | 5-minute ground-item lifetime. |
| `ChunkGrid.ChunkSize` | `Spatial/ChunkGrid.cs:12` | 32 | Tiles per chunk edge; also used by `NpcSpawner` world-coordinate reconstruction. |
| `ChunkGrid.GetNeighborhood` radius | `Spatial/ChunkGrid.cs:53` | 2 (default) | 5×5 chunk scan for NPC target acquisition and client AOI. |
| `Pathfinder.FindPath` `maxRange` | `Spatial/Pathfinder.cs:9` | 20 (default) | `maxSteps = 400` node expansions. |
| Flee path `maxRange` | `Npc/FleeBehavior.cs:28` | 12 | Flee path expansion cap. |
| `Globals.MaxInventory` | `Definitions/Globals.cs:12` | 30 | Inventory slot count used by `PlayerSpawner` and party/trade services. |
| `Globals.MaxHotbar` | `Definitions/Globals.cs:14` | 10 | Hotbar slot count. |
| `Globals.AttackSpeed` | `Definitions/Globals.cs:17` | 750 (ms) | Used by the **client** attack animation only; the server uses `AttackSpeedTicks`. |
| `Config.NumPoints` | `Definitions/ServerConfig.cs:15` | 3 | Attribute points granted per level-up. |
| `Config.MaxPartyMembers` | `Definitions/ServerConfig.cs:14` | 3 | Enforced in `PartyService`, not in the simulation. |
| `Equipment.Count` | `Definitions/Items/Equipment.cs` | 5 | Weapon, Armor, Helmet, Shield, Amulet — size of `EquipmentState.Slots`. |
| `Attribute.Count` | `Definitions/Characters/Attribute.cs` | 5 | Strength, Resistance, Intelligence, Agility, Vitality. |
| `Vital.Count` | `Definitions/Characters/Vital.cs` | 2 | Hp, Mp. |

### 9.2 Magic numbers embedded in systems

| Value | Location | Meaning |
| --- | --- | --- |
| `TicksPerSecond / 2` (10) | `NpcBrainSystem.cs:23`, `PathFollowSystem.cs:15` | 2 Hz AI / path-step cadence. |
| `Random.Shared.Next(0, 3) != 0` | `IdleBehavior.cs:14`, `WanderBehavior.cs:11` | 1-in-3 chance to act per AI tick. |
| `Random.Shared.Next(0, 4)` | `IdleBehavior.cs:16`, `WanderBehavior.cs:13` | Random direction index 0–3 (`Up, Down, Left, Right`). |
| `pos.X + ((pos.X - targetPos.X) * 4)` | `FleeBehavior.cs:25-26` | Flee destination = target vector scaled by 4. |
| `dx + dy <= 1` | `AggressiveBehavior.cs:26` | Manhattan adjacency threshold for melee. |
| `Random.Shared.Next(1, 99)` | `DeathSystem.cs:63` | Drop roll range (1–98); `Chance >= 99` never drops. |
| `50 * level * (level + 1)` | `LevelingFormulas.cs:13` | XP required for next level. |
| `1.15 / 1.55 / 1.85 / 2.3`, `< 3 / < 6 / < 10`, `min(15, diff)` | `LevelingFormulas.cs:23-28` | Party XP level-difference weighting. |
| `victimExperience / 10` | `LevelingSystem.cs:41-42`, `:49` | PvP XP transfer and victim XP penalty (10 %). |
| `value / 2` | `LevelingSystem.cs:145` | Share of XP pool distributed to party members. |
| `(maxVital / 20) + (vitality * 3 / 10)` / `(maxVital / 20) + (intelligence / 10)` | `VitalFormulas.cs:31-32` | HP / MP regen per interval. |
| `(baseVital + vitality * level * 9 / 8) + 1` / `(baseVital + intelligence * level * 5 / 8) + 1` | `VitalFormulas.cs:21-22` | Max HP / MP; evaluated only in `PlayerSpawner`. |
| `c < 32 || c > 126` | `ChatSystem.cs:18` | Printable-ASCII chat filter. |
| `PlayerSpawner` `data.Hp > 0 ? data.Hp : maxHp` | `PlayerSpawner.cs:45-46` | Persisted 0 HP is replaced by max HP on login. |
| `shopSoldIndex`, `inventorySlotIndex`, `attributeNum`, `equipSlot`, `use.EquipType` used as array indices | `ShopSystem.cs:73`, `:117`; `LevelingSystem.cs:73`; `EquipmentSystem.cs:37`, `:62`; `CombatSystem.cs:144` | Unvalidated indices; out-of-range values throw (`IndexOutOfRangeException`) rather than being rejected. |

## 10. Extension Points

### 10.1 Add a simulation system
1. Create a `public sealed class XSystem : ISimulationSystem` in `src/CryBits.Simulation/Systems/<Domain>/`.
2. Implement `Execute(World world, Tick tick)`; read intents from `tick.Intents.All`, raise facts into `tick.Events`.
3. Register it in `HostPipelineBuilder.Build` (`src/CryBits.Host/HostPipelineBuilder.cs:20-35`) at the exact position required by its read/write dependencies; there is no other registration point (the embedded offline host reuses this builder, `EmbeddedHostRunner.cs:81`).
4. If it must run after the replication step, note that `DeltaReplicator` is appended last by the same builder.

### 10.2 Add an intent
1. Declare a `record` deriving from `Intent` with `[MemoryPackable]` in `src/CryBits.Simulation/Intents/`.
2. Register a wire tag in `src/CryBits.Server/Program.cs:33-59` **and** the mirrored list in `src/CryBits.Client/Game.cs:120-141`.
3. Handle it in a system (`switch`/pattern match on `tick.Intents.All`), or in `IntentIngress.Handle` if it should be intercepted before the funnel (`src/CryBits.Host/Ingress/IntentIngress.cs:32-53`; interception also rewrites `SourceEntityId`).
4. Intents without a registered tag can only be submitted in-process (e.g. `XpShareIntent` from `PartyService`, `TradeCommitIntent` from `TradeService`).

### 10.3 Add an event
1. Declare `sealed record XEvent(long TickNumber, …) : SimEvent(TickNumber)` in `src/CryBits.Simulation/Events/`.
2. Consume it in a system with a later pipeline index (same tick) — otherwise it is only visible next tick if the producer is later in the order.
3. If clients need a packet, add a branch in `EventFanout.Fanout` (`src/CryBits.Host/Replication/EventFanout.cs:20-33`).

### 10.4 Add a component
1. Declare a `[MemoryPackable] public sealed partial record` in `src/CryBits.Simulation/Components/`.
2. Register an unused id in `ComponentTypes.RegisterDefault` (`src/CryBits.Simulation/ComponentTypes.cs:8-29`; 17 and 18 are currently unused) if it must replicate.
3. Populate it in `PlayerSpawner`/`NpcSpawner`/`GroundItemSpawner`, or at runtime in a system.

### 10.5 Add NPC behaviour
1. Implement `INpcBehavior.GetNextAction` (`Systems/Npc/INpcBehavior.cs:6-9`).
2. Add the instance field and selection rule in `NpcBrainSystem.PickBehavior` (`NpcBrainSystem.cs:52-62`).
3. Behaviours may return an `Intent` or `null`, and may write components directly (as `IdleBehavior` and `AggressiveBehavior` do with `Position`/`PathFollow`).

## 11. Cross-Cutting Observations

### 11.1 Same-tick vs next-tick interaction matrix

| Producer (index) | Write / event | Consumed same tick by | Consumed next tick by |
| --- | --- | --- | --- |
| NpcBrain (2) | `MoveIntent`, `AttackIntent` in `tick.Intents` | Movement (4), Combat (5) | — |
| NpcBrain (2) | `PathFollow` set | PathFollow (3) — step is taken the same tick | — |
| NpcBrain (2) | `NpcState.TargetId` (set/cleared there) | — | itself (2), next AI pass |
| PathFollow (3) | `MoveIntent` | Movement (4) | — |
| Movement (4) | `Position` | Combat (5) facing/target tile, Inventory (10) collect tile, Chat (14) map channel, DeltaReplicator (16) | NpcBrain (2) sight/scan, later Combat (5)/Chat (14) ticks |
| Movement (4) | `PlayerStartedMovingEvent` | Shop (13) closes shop | — |
| Combat (5) | `CombatAttackEvent` | Aggro (6) | — |
| Combat (5) | `PlayerDiedEvent`, `NpcDiedEvent` | Leveling (7), Death (8), NpcRespawn (15) | — |
| Combat (5) | `NpcAttackedEvent` | Shop (13) opens shop | — |
| Combat (5) | `AttackCooldown`, `Vitals`, `AttackHit` | — | Combat (5) itself; VitalsRegen (1) |
| Aggro (6) | `NpcState.TargetId` | — | NpcBrain (2) on the next AI pass |
| Leveling (7) | `LevelComponent`, `AttributesComponent` | DeltaReplicator (16) | VitalsRegen (1) via attributes, Combat (5) via attributes |
| Death (8) | `Vitals`, `Position`, `MapLoadingTag` | DeltaReplicator (16) | Movement (4) blocks while tag set; Combat (5) uses new position |
| Death (8) | `PlayerWarpedEvent` | Shop (13) leaves shop, EventFanout (16) sends map | — |
| Death (8) | `LootDroppedEvent` | GroundItem (11) spawns the entity | — |
| Equipment (9) | `ItemEquippedEvent` | Inventory (10) returns the old item / drops it | — |
| Equipment (9) | `ItemTakenEvent` | Inventory (10) removes the equipped unit | — |
| Equipment (9) | `EquipmentState`, `AttributesComponent` | — | Combat (5) weapon damage & defense, VitalsRegen (1) |
| Inventory (10) | `LootDroppedEvent` | GroundItem (11) | — |
| Inventory (10) | `InventorySwappedEvent` | Hotbar (12) re-points references | — |
| Inventory (10) | `ItemUsedEvent(DirectUse: false)` | — | Equipment (9) on the next tick |
| Inventory (10) | `XpAwardedEvent`, `PlayerDiedEvent` (potion) | — | Leveling (7) and Death (8) on the next tick |
| Inventory (10) | `InventoryState` | Shop (13) reads inventory for buy/sell prechecks, DeltaReplicator (16) | Shop (13) on later ticks (settled inventory) |
| Inventory (10) | `HotbarState` (via `TakeItem`) | DeltaReplicator (16) | Hotbar (12) on its next mutation |
| GroundItem (11) | ground-item entities | DeltaReplicator (16) | Inventory (10) `CollectItem` |
| Hotbar (12) | `HotbarState` | DeltaReplicator (16) | — |
| Hotbar (12) | `ItemUsedEvent(DirectUse: true)` | — | Inventory (10) re-emits `ItemUsedEvent(false)`, Equipment (9) ignores (empty item id) |
| Shop (13) | `ItemTakenEvent`, `ItemGivenEvent` | — | Inventory (10) applies the transfer on the next tick |
| Shop (13) | `ShopState` | — | Combat (5) blocks attacking while shopping |
| Shop (13) | `ChatMessageEvent` | EventFanout (16) | — |
| Chat (14) | `ChatMessageEvent` | EventFanout (16) | — |
| NpcRespawn (15) | NPC entities | DeltaReplicator (16) | NpcBrain (2), PathFollow (3), Movement (4) |

Intents appended by systems during the tick are seen by later systems in the same tick because every consumer re-enumerates `tick.Intents.All` (e.g. `MovementSystem.cs:15`, `CombatSystem.cs:25`); no system removes intents from the buffer.

### 11.2 Inventory of implemented game rules

| Rule | System | Formula / constant | Location |
| --- | --- | --- | --- |
| Melee damage | Combat | `Strength + equipped WeaponDamage` | `CombatFormulas.cs:9-10`, `CombatSystem.cs:101-102` |
| Defense | Combat | `Resistance` | `CombatFormulas.cs:12` |
| Net damage | Combat | `max(0, attack - defense)` | `CombatFormulas.cs:14-15` |
| Attack cadence | Combat | 15 ticks (750 ms) after a damaging hit | `CombatSystem.cs:39-40`, `:99` |
| Melee range | Combat | one adjacent tile; facing tile when no target | `CombatSystem.cs:45-55` |
| PvP restriction | Combat | blocked on `Moral.Pacific` maps | `CombatSystem.cs:66-71` |
| Friendly NPC immunity | Combat | no damage, no cooldown | `CombatSystem.cs:79` |
| Shopkeeper interaction | Combat + Shop | attacking a shopkeeper opens its shop instead of damaging | `CombatSystem.cs:80-84`, `ShopSystem.cs:37-51` |
| Aggro on being hit | Aggro | target set only if currently null | `AggroSystem.cs:20-21` |
| NPC sight | NpcBrain | Euclidean distance ≤ `Npc.Sight`; scan 5×5 chunks | `NpcBrainSystem.cs:100-107`, `:119-132` |
| NPC flee threshold | NpcBrain | `Hp * 100 <= MaxHp * FleeHealth` | `NpcBrainSystem.cs:57-59` |
| NPC flee destination | Flee | target + 4× offset, path range 12 | `FleeBehavior.cs:25-29` |
| NPC chase | Aggressive | A* to target, then one `MoveIntent` per path step at 2 Hz | `AggressiveBehavior.cs:32-38`, `PathFollowSystem.cs:31-33` |
| NPC wander/idle | Wander/Idle | 1-in-3 per AI tick, random of 4 directions | `WanderBehavior.cs:11-14`, `IdleBehavior.cs:13-17` |
| Movement legality | Movement | target tile unblocked and free of `CollidableTag` | `MovementSystem.cs:45-49` |
| Player death | Death | full HP/MP restore + warp to class spawn | `DeathSystem.cs:37-49` |
| NPC death | Death | loot rolls, then entity destroyed | `DeathSystem.cs:61-67` |
| Loot roll | Death | `Next(1, 99) <= Chance`, one roll per drop entry | `DeathSystem.cs:61-65` |
| Loot lifetime | GroundItem | `GroundItemDespawnTicks` = 6000 ticks | `DeathSystem.cs:65`, `SimulationConstants.cs:8` |
| NPC respawn delay | NpcRespawn | `SpawnTime` seconds × 20 ticks | `NpcRespawnSystem.cs:24-26` |
| PvP XP transfer | Leveling | killer `+= victimXp / 10`, victim `= victimXp / 10` | `LevelingSystem.cs:34-51` |
| NPC kill XP | Leveling | `Npc.Experience` to the player killer | `LevelingSystem.cs:53-60` |
| Level-up threshold | Leveling | `50 * level * (level + 1)` | `LevelingFormulas.cs:13`, `LevelingSystem.cs:100-115` |
| Level-up reward | Leveling | `Config.NumPoints` (default 3) per level | `LevelingSystem.cs:111`, `ServerConfig.cs:15` |
| Attribute points | Leveling | `+1` to one attribute per point, no recompute of max vitals | `LevelingSystem.cs:64-76` |
| Party XP weights | Leveling | `1 / k^min(15, |Δlevel|)` with k = 1.15/1.55/1.85/2.3 | `LevelingFormulas.cs:20-29` |
| Party XP split | Leveling | half of the award distributed by weight, remainder to killer | `LevelingSystem.cs:120-152` |
| HP/MP regen | Regen | `max/20 + vitality*3/10` (HP), `max/20 + intelligence/10` (MP) every 100 ticks | `VitalFormulas.cs:27-35`, `SimulationConstants.cs:7` |
| Max HP/MP | PlayerSpawner | `base + attr*level*9/8 + 1` (HP), `base + attr*level*5/8 + 1` (MP) | `VitalFormulas.cs:21-22` |
| Equipment stats | Equipment | add `EquipAttribute`, subtract replaced item's values | `EquipmentSystem.cs:43-48`, `:67-69` |
| Weapon damage | Combat | `Item.WeaponDamage` of the `Equipment.Weapon` slot only | `CombatSystem.cs:141-147` |
| Bind on equip | Equipment | cannot be unequipped | `EquipmentSystem.cs:65` |
| Bind on pickup | Inventory | cannot be dropped | `InventorySystem.cs:202` |
| Potion effect | Inventory | `PotionVital` added per vital, clamped `[0, max]`; XP from `PotionExperience`; consumed only when useful | `InventorySystem.cs:239-266` |
| Item use requirements | Inventory | `ReqLevel`, optional `ReqClassId` | `InventorySystem.cs:221-233` |
| Inventory stacking | Inventory | stacks only when `Item.Stackable`; requires a free slot | `InventorySystem.cs:145-155` |
| Hotbar mapping | Hotbar | `SlotType.Item` points at an inventory slot; re-pointed on inventory swap | `HotbarSystem.cs:61-67`, `:70-88` |
| Shop price (buy) | Shop | pay `ShopItem.Price` (currency units) for `ShopItem.Amount` items | `ShopSystem.cs:85-102` |
| Shop price (sell) | Shop | receive `BuyEntry.Price * amount` currency | `ShopSystem.cs:140` |
| Chat validation | Chat | printable ASCII only, player must be alive | `ChatSystem.cs:18-24` |
| Chat channels | Chat | Global / Map / Private / Local (sender-only) | `ChatSystem.cs:28-68` |

### 11.3 Gameplay domains not present in the simulation

Verified by absence of types, intents, events, components or systems in `src/CryBits.Simulation`:

| Domain | Status / where it actually lives |
| --- | --- |
| Party membership | **Not in the simulation.** `PartyService` holds `List<PartySession>` in Host memory (`src/CryBits.Host/Services/Party/PartyService.cs:20`, `PartySession.cs:5-9`). Party intent dispatch is intercepted before the funnel (`IntentIngress.cs:44-51`). The only simulation contact is `XpShareIntent` → `XpShareComponent` (`PartyService.cs:147-155`, `LevelingSystem.cs:20-26`) and `LevelingSystem.PartySplitXp`. |
| Trade sessions/offers/confirmation | **Not in the simulation.** `TradeService` holds `_activeTrades` and `_pendingInvitations` with `TradeSession` offers in Host memory (`TradeService.cs:20-21`, `TradeSession.cs:8-17`); intents are intercepted at `IntentIngress.cs:32-43`. The simulation only executes the final transfer via `TradeCommitIntent` (`InventorySystem.cs:52-84`), which `TradeService.CommitTrade` submits in-process (`TradeService.cs:141`). No currency is transferred by trade, and `TradeCommitIntent` has no wire tag. |
| Quests | None: no quest types, components, intents, or NPC quest fields. |
| Guilds | None. |
| Banks / shared storage | None; inventory is the only container. |
| Crafting / gathering / professions | None. |
| Skills / spells / mana spend | None; `Mp` is regenerated and restored but never consumed by any system. |
| Status effects, buffs, debuffs, DoTs | None. |
| Ranged/projectile/AoE attacks | None; melee is a single adjacent tile (`CombatSystem.cs:45-55`). |
| Critical hits, hit chance, evasion, resistances by damage type | None; damage is deterministic (`CombatFormulas.cs`). |
| PvP flagging, duels, arenas | None beyond the `Moral.Pacific` map check. |
| Loot rights, need/greed rolls, party loot | None; drops are free-for-all ground entities. |
| NPC dialogue / scripting / vendors with stock | None; the only NPC speech is `Npc.SayMsg` on sight (`NpcBrainSystem.cs:137-139`). |
| Item durability, weight, bag capacity beyond 30 slots | None. |
| Death penalty timer / corpse / ghost state | None; death heals and warps immediately (`DeathSystem.cs:37-49`). |
| Instance/dungeon management, spawn zones | None; NPCs come from `Map.Npc` and are respawned by index (`NpcRespawnSystem.cs:24-26`). |
| Persistence of party/trade state | None; both are in-memory Host objects and are lost on disconnect/restart (party cleanup at `PartyService.cs:136-140`). |
| Chat logging/moderation/mute | None; chat is validated and routed only. |

### 11.4 Ordering and state observations

- **Two systems throttle themselves from a private field.** `NpcBrainSystem._lastTick` (`:19`, `:23-24`) and `PathFollowSystem._lastTick` (`:11`, `:15-16`) are per-instance and never reset; `_lastTick` starts at `0`, so the first AI decision and first path step occur at tick 10, and regeneration at tick 100 (`VitalsRegenSystem.cs:12`, `:16-17`).
- **`tick.Intents` is mutated while it is being iterated by later systems, not by the producer.** `NpcBrainSystem` and `PathFollowSystem` append before `MovementSystem`/`CombatSystem` enumerate, so no collection-modified exception occurs; a system that appended during its own enumeration would.
- **`InventorySystem` both produces and consumes the same event types.** `ItemUsedEvent(DirectUse: true)` is consumed inside the producing system only when an event from an *earlier* system (or a previous tick) exists; its own emission at `:237` is only seen by `EquipmentSystem` next tick.
- **Shop settlement is one tick delayed** (§6.15) while shop chat feedback and `ShopState` are immediate; `CombatSystem` uses `ShopState` from the previous tick to block attacks.
- **`MapLoadingTag` has no simulation-side remover** (`DeathSystem.cs:47` is the only writer inside `Simulation`); removal happens in Host (`CharacterService.cs:270`, `ContentService.cs:135`).
- **`GiveItem` requires a free slot even to stack** (`InventorySystem.cs:145-155`), and `stackSlot` is the *last* matching slot because the scan does not break (`:139-140`).
- **`TakeItem` clears only the first hotbar entry** that references a fully-consumed inventory slot (`:176-183`) and writes `HotbarState` inside the loop before breaking.
- **`Shop.FindBought` throws instead of returning null** (`Definitions/Shops/Shop.cs:19`), making the "store doesn't buy this item" branch at `ShopSystem.cs:120-125` unreachable.
- **`ShopSystem.Buy` prints the price as a quantity** in the success message (`"You bought " + shopSold.Price + "x " + soldItemName`, `:103-104`), while the granted amount is `shopSold.Amount` (`:102`).
- **`CombatSystem` does not zero HP on a lethal hit**; it emits a death event and leaves `Vitals.Hp` unchanged (`:118-130`). `DeathSystem` then restores players to full HP (`:37-38`) and destroys NPCs (`:67`). A lethal potion (HP clamped to 0) is the only path that writes `Hp = 0` (`InventorySystem.cs:254`, `:262-263`).
- **`Experience` is divided by 10 twice on PvP death**: the killer's award and the victim's penalty both read the same pre-update value (`LevelingSystem.cs:41-49`).
- **`PartySplitXp` recurses through `GiveExperience`** whenever recipients themselves carry `XpShareComponent` (§6.9), which `PartyService` always sets.
- **`PlayerSpawner` computes `MaxHp`/`MaxMp` once** from class base vitals and persisted level (`PlayerSpawner.cs:21-26`); `AddPoint`, equipment and level-ups never recompute them, so `MaxHp` stays at the login-time value.
- **`World.Destroy` removes from the spatial grid twice**: once implicitly through the `Position` Removed event (`World.cs:51` → `World.cs:32-33`) and once explicitly (`World.cs:53`).
- **`EntityRegistry.Destroy` stamps removal version `0`**, not the current tick (`EntityRegistry.cs:32`).
- **`Random.Shared` is the only RNG** and appears in `IdleBehavior`, `WanderBehavior`, `DeathSystem` and `NpcSpawner`; there is no world-scoped or tick-seeded generator, so replays of the same input are not reproducible.
- **No wall-clock time is used anywhere in `Systems`**; the only wall clock in the loop is `PeriodicTimer` in `TickDriver` (`TickDriver.cs:12`).
- **`CombatSystem` clears `AttackHit` for every entity at the start of each execution** (`:22-23`), so the component represents only the current tick's swing.
- **Unvalidated array indices** exist in `ShopSystem` (`:73`, `:117`), `LevelingSystem` (`:73`), `EquipmentSystem` (`:37`, `:62`), `CombatSystem` (`:144`), and `InventorySystem` swap (`:42-46`); these throw rather than no-op when out of range.
- **Chat and shop messages share one event type** (`ChatMessageEvent`) with different colours (`White` vs `Red`/`Green`, `ChatSystem.cs`, `ShopSystem.cs:87-104`).

## 12. Open Questions

1. Where is `PathFollow` cleared when an NPC loses its target mid-path? `NpcBrainSystem.cs:32-38` removes it only when the entity has no live target; a cancelled target while a path exists is otherwise resolved by `PathFollowSystem` finishing the path. Confirm intended behaviour against `Systems/Npc/NpcBrainSystem.cs`.
2. Is the one-tick settlement delay for shop and hotbar actions intentional? It follows from index order (`HostPipelineBuilder.cs:28-33`) plus `InventorySystem`'s event loop (`InventorySystem.cs:87-125`); no comment in either file states intent.
3. Should `MapLoadingTag` be cleared by the simulation after `PlayerWarpedEvent`? Only Host clears it (`CharacterService.cs:270`, `ContentService.cs:135`), so a warp triggered by `DeathSystem` blocks movement until the client requests the map.
4. Is the recursion in `PartySplitXp` intended to redistribute XP among members repeatedly? The behaviour follows from `GiveExperience` (`LevelingSystem.cs:83-84`) and `PartyService.SyncPartyToSimulation` (`PartyService.cs:147-155`); no guard exists.
5. What consumes `PlayerDisconnectedEvent`? It is emitted from `CharacterService.Leave` (`src/CryBits.Host/Services/CharacterService.cs:167`) but no system in `CryBits.Simulation` or `EventFanout` branches on it.
6. Where are `AttackHit.VictimTileX/Y` used besides client rendering? Client consumption is in `src/CryBits.Client/Systems/Combat/AttackHitSystem.cs`; no server-side reader exists.
7. Is `Config.NumPoints` validated anywhere (byte 0 would make level-ups grant no points)? `ServerConfig.cs:15` and `LevelingSystem.cs:111` are the only references.
