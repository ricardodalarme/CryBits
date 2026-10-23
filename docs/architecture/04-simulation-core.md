# Simulation Core

## 1. Purpose & Scope

`CryBits.Simulation` is the authoritative, engine-agnostic game-state layer shared by the server host and the client. It owns the entity/component store, the tick-time system pipeline, the deferred command buffer, the intent and event buffers, the spatial index, the tile pathfinder, the entity spawners, and the pure combat/leveling/vital formulas.

This document covers `src/CryBits.Simulation/Core/**`, `Components/**`, `Events/**`, `Intents/**`, `Spatial/**`, `Spawners/**`, `Formulas/**`, plus `ComponentTypes.cs`, `SimulationConstants.cs`, and `Systems/ISimulationSystem.cs`. The concrete `Systems/*` implementations are covered only to the extent needed to determine ordering, intent consumers, event producers, and real usage patterns; each system's internal rules belong to the systems document.

The project contains no rendering, networking, persistence, or UI code. It has no notion of a "frame": everything advances in discrete integer ticks.

## 2. Position in the Architecture

### References out

| Direction | Target | Why |
|---|---|---|
| Project reference | `CryBits.Definitions` | `DefinitionCatalog`, `Map`/`MapChunk`/`TileData`, `Npc`, `Item`, `Class`, `Character`, `Direction`, `Movement`, `Attribute`, `Vital`, `ItemSlot`, `HotbarSlot`, `Globals` (`src/CryBits.Simulation/CryBits.Simulation.csproj:18`) |
| Project reference | `CryBits.Protocol` | `ComponentTypeRegistry` only — used by `ComponentTypes.RegisterDefault()` (`src/CryBits.Simulation/CryBits.Simulation.csproj:19`, `src/CryBits.Simulation/ComponentTypes.cs:1`) |
| Package | `MemoryPack` | `[MemoryPackable]` on `EntityId` and every replicable component/intent (`src/CryBits.Simulation/CryBits.Simulation.csproj:14`) |

`CryBits.Protocol` does **not** reference `CryBits.Simulation`; the registry is generic (`Register<T>(byte)`) so the tag map can live in Protocol while the registrations live in Simulation.

### Referenced by

| Consumer | Usage |
|---|---|
| `CryBits.Host` | Owns one authoritative `World`, builds the `TickPipeline`, drives it at 20 Hz, drains intents from the network into the pipeline, and replicates dirty state/events (`src/CryBits.Host/HostPipelineBuilder.cs:17`, `src/CryBits.Host/Core/WorldHost.cs:45`) |
| `CryBits.Client` | Owns a local mirror `World` constructed with `enableDirtyTracking: false`, populated by packet appliers, and read by renderers/view models (`src/CryBits.Client/Core/GameSession.cs:63`) |
| `CryBits.Client.Launcher` | Embedded/offline host; runs the Host pipeline in-process (`src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:142`) |

### Runtime processes

| Process | World instance | TickPipeline |
|---|---|---|
| Server (`CryBits.Server` → `CryBits.Host`) | 1 authoritative | 16 stages |
| Client | 1 mirror, no dirty tracking | none — client uses `SystemScheduler` + `IClientSystem`, a different interface (`src/CryBits.Client/Core/GameSession.cs:112`) |
| Launcher (offline) | 1 authoritative | same as Host |

The client never constructs a `Tick` and never executes `TickPipeline`, `IntentBuffer`, or `EventBuffer`. Its mirror world is advanced by `SystemScheduler.Update(World, float dt)` over `IClientSystem` implementations (`src/CryBits.Client/Systems/SystemScheduler.cs:15-18`), a different interface with a `float` delta instead of a tick number.

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
|---|---|---|
| Entity | An identity with no data of its own. Represented only by an `EntityId`; all state lives in components keyed by that id. | `src/CryBits.Simulation/Core/EntityId.cs:6` |
| `EntityId` | `readonly partial record struct EntityId(long Value)`, `[MemoryPackable]`. Wraps a monotonically increasing `long`. | `src/CryBits.Simulation/Core/EntityId.cs:6` |
| Component | A `sealed record` (reference type) with `init`-only members. There is no base component interface, no registration on the type system, and no archetype. | `src/CryBits.Simulation/Components/*` |
| Tag component | A zero-field record used purely as a membership marker (`PlayerTag`, `NpcTag`, `GroundItemTag`, `CollidableTag`, `MapLoadingTag`). | `src/CryBits.Simulation/Components/PlayerTag.cs:6` |
| Type-keyed sparse store | The storage model: one dictionary per component `Type`, each mapping the entities that currently have that component. | `src/CryBits.Simulation/Core/EntityRegistry.cs:6` |
| Component version | The `World.TickCount` value at which a component for an entity was last written. Used by replication to skip components the client already acknowledged. | `src/CryBits.Simulation/Core/EntityRegistry.cs:7`, `:65` |
| Removal version | The tick at which a component was removed (or `0` when the whole entity was destroyed). Used to replicate removals. | `src/CryBits.Simulation/Core/EntityRegistry.cs:8`, `:110` |
| Dirty | A `HashSet<EntityId>` of entities whose component set changed since the last replication pass. | `src/CryBits.Simulation/Core/DirtyTracking.cs:5` |
| Tick | One simulation step. A record bundling the tick number with the per-tick intent and event buffers. | `src/CryBits.Simulation/Core/Tick.cs:6` |
| Intent | A request to change state, expressed as an immutable record. Produced by the network or by a system; consumed by exactly one system. | `src/CryBits.Simulation/Intents/Intent.cs:5` |
| Sim event | A fact that already happened during a tick, expressed as an immutable record in a per-tick buffer. Consumed by later systems in the same tick, or translated to a network message. | `src/CryBits.Simulation/Events/SimEvent.cs:3` |
| Component event | A synchronous notification raised by `World.Set`/`World.Remove` (`ComponentAdded<T>`, `ComponentChanged<T>`, `ComponentRemoved<T>`). Not buffered; distinct from a sim event. | `src/CryBits.Simulation/Events/ComponentEvents.cs:5` |
| Chunk | A fixed 32×32-tile square. Used both as the map storage unit (`MapChunk`) and as the spatial-index bucket. | `src/CryBits.Simulation/Spatial/ChunkGrid.cs:12` |
| AOI radius | Chunk radius used for interest management: `2` chunks, i.e. a 5×5 chunk window (160×160 tiles). | `src/CryBits.Host/Replication/InterestManager.cs:12` |
| Spawner | A static factory that composes an entity out of components from a definition. | `src/CryBits.Simulation/Spawners/` |
| Formula | A static, pure, allocation-free arithmetic function. No world access. | `src/CryBits.Simulation/Formulas/` |

## 4. Directory & File Map

All paths in this section are relative to `src/CryBits.Simulation/`.

### Core/ — world, storage, scheduling

| File | Lines | Responsibility |
|---|---|---|
| `Core/EntityId.cs` | 6 | Defines the `EntityId` record struct. |
| `Core/EntityRegistry.cs` | 146 | Sparse type-keyed component storage, id allocation, version bookkeeping, destruction, component enumeration. |
| `Core/World.cs` | 78 | `World` composition root: catalog, map definitions, spatial grid, tick counter, registry, events, dirty tracking; `Destroy`, `Clear`, `FindPlayer`, `SpawnBuilder`. |
| `Core/World.Entity.cs` | 92 | `World` partial: `Create`, `IsAlive`, `Get`, `Has`, `Set`, `Update`, `Remove`, `DestroyWhere`, plus the change-detection and component-event dispatch rules. |
| `Core/WorldEvents.cs` | 130 | Multicast component-event hub, `ComponentObserver<T>` fluent builder, subscription objects, tag/entity filtering. |
| `Core/Tick.cs` | 9 | `Tick(long TickNumber, IntentBuffer Intents, EventBuffer Events)`. |
| `Core/TickPipeline.cs` | 20 | Ordered `List<ISimulationSystem>`; `AddSystem` / `Execute`. No phases or priority. |
| `Core/CommandBuffer.cs` | 48 | Defers `Set`/`Update`/`Remove`/`Destroy` closures until `Flush()`; `Create()` is immediate. |
| `Core/DirtyTracking.cs` | 12 | `HashSet<EntityId>` of entities changed since last clear. |

### Components/ — 20 records, all mutable-by-replacement

| File | Lines | Responsibility |
|---|---|---|
| `Components/Position.cs` | 7 | `(Guid MapId, int X, int Y, Direction Direction)`. The only component the spatial grid indexes. |
| `Components/Vitals.cs` | 6 | `(short Hp, short Mp, short MaxHp, short MaxMp)`. |
| `Components/LevelComponent.cs` | 10 | `(short Level, int Experience, short Points)` plus computed `ExpNeeded`. |
| `Components/AttributesComponent.cs` | 6 | `(short[] Values)` indexed by `Attribute`. |
| `Components/PlayerAppearance.cs` | 7 | `(string Name, Guid ClassId, short TextureNum, Gender Gender)`. |
| `Components/InventoryState.cs` | 18 | `(ItemSlot[] Slots)` plus `CountFreeSlots()`. |
| `Components/EquipmentState.cs` | 6 | `(Guid[] Slots)` indexed by `Equipment`. |
| `Components/HotbarState.cs` | 7 | `(HotbarSlot[] Slots)`. |
| `Components/AttackCooldown.cs` | 6 | `(long NextAllowedTick)`. Last-attack timestamp. |
| `Components/AttackHit.cs` | 6 | `(EntityId? VictimId, int VictimTileX, int VictimTileY)`. Transient one-tick attack marker; cleared at the start of every `CombatSystem` run. |
| `Components/NpcState.cs` | 7 | `(int Index, Guid NpcDefId, EntityId? TargetId)`; `Index` is the map's NPC slot index, used for respawn. |
| `Components/GroundItem.cs` | 6 | `(Guid ItemDefId, short Amount, long DespawnTick)`. |
| `Components/ShopState.cs` | 6 | `(Guid? ShopId)`; presence of this component means "player has a shop window open". |
| `Components/XpShareComponent.cs` | 7 | `(List<EntityId> Recipients)`; party XP routing list. |
| `Components/PathFollow.cs` | 9 | `(List<Direction> Steps, int NextIndex)` with `IsComplete` / `CurrentStep`. Server-only; unregistered and not `[MemoryPackable]`. |
| `Components/PlayerTag.cs` | 6 | Membership marker. |
| `Components/NpcTag.cs` | 6 | Membership marker. |
| `Components/GroundItemTag.cs` | 6 | Membership marker. |
| `Components/CollidableTag.cs` | 6 | Blocks tile entry for other entities (`MovementSystem`). Attached to players and NPCs, never to ground items. |
| `Components/MapLoadingTag.cs` | 6 | Freezes movement while a client is receiving map data. |

### Events/ — sim-event records and the per-tick buffer

| File | Lines | Responsibility |
|---|---|---|
| `Events/SimEvent.cs` | 3 | `abstract record SimEvent(long TickNumber)`. |
| `Events/EventBuffer.cs` | 15 | Append-only `List<SimEvent>` exposed as `IReadOnlyList<SimEvent>`; `Emit`, `Clear`. |
| `Events/ComponentEvents.cs` | 22 | `ComponentAdded<T>`, `ComponentChanged<T>`, `ComponentRemoved<T>` readonly structs (synchronous notification payloads, not buffered). |
| `Events/ChatMessageEvent.cs` | 6 | `(EntityId RecipientId, string Text, int ColorArgb)`. |
| `Events/CombatAttackEvent.cs` | 6 | `(EntityId AttackerId, EntityId? VictimId, Guid MapId, bool Hit)`. |
| `Events/InventorySwappedEvent.cs` | 6 | `(EntityId EntityId, short SlotOld, short SlotNew)`. |
| `Events/ItemEquippedEvent.cs` | 6 | `(EntityId PlayerId, int EquipSlot, Guid? ItemId, Guid? OldItemId)`. |
| `Events/ItemGivenEvent.cs` | 6 | `(EntityId EntityId, Guid ItemId, short Amount)`. |
| `Events/ItemTakenEvent.cs` | 6 | `(EntityId EntityId, byte SlotIndex, short Amount)`. |
| `Events/ItemUsedEvent.cs` | 6 | `(EntityId PlayerId, int SlotIndex, Guid ItemId, bool DirectUse)`. |
| `Events/LootDroppedEvent.cs` | 10 | `(Guid MapId, int X, int Y, Guid ItemId, short Amount, long DespawnTick)`. |
| `Events/NpcAttackedEvent.cs` | 6 | `(EntityId AttackerId, EntityId NpcInstanceId)`. |
| `Events/NpcDiedEvent.cs` | 11 | `(EntityId EntityId, Guid MapId, Guid NpcDefId, int NpcIndex, EntityId? SourceId)`. |
| `Events/PlayerDiedEvent.cs` | 5 | `(EntityId EntityId, EntityId? SourceId)`. |
| `Events/PlayerDisconnectedEvent.cs` | 5 | `(EntityId PlayerId)`. |
| `Events/PlayerStartedMovingEvent.cs` | 5 | `(EntityId PlayerId)`. |
| `Events/PlayerWarpedEvent.cs` | 10 | `(EntityId PlayerId, Guid OldMapId, Guid NewMapId, bool NeedsMapData)`. |
| `Events/XpAwardedEvent.cs` | 5 | `(EntityId EntityId, int Amount)`. |

No event record carries `[MemoryPackable]`; sim events never cross the wire.

### Intents/ — 27 intent records plus the buffer

| File | Lines | Responsibility |
|---|---|---|
| `Intents/Intent.cs` | 5 | `abstract record Intent(EntityId SourceEntityId)`. |
| `Intents/IntentBuffer.cs` | 12 | `List<Intent>` exposed as `IReadOnlyList<Intent>`; `Enqueue`, `Clear`. |
| `Intents/ChatIntents.cs` | 9 | `ChatMessageIntent`. |
| `Intents/CombatIntents.cs` | 7 | `AttackIntent`. |
| `Intents/HotbarIntents.cs` | 16 | `HotbarAddIntent`, `HotbarSwapIntent`, `HotbarUseIntent`. |
| `Intents/InventoryIntents.cs` | 21 | `CollectItemIntent`, `DropItemIntent`, `InventoryUseIntent`, `InventorySwapIntent`, `EquipmentRemoveIntent`. |
| `Intents/MovementIntents.cs` | 9 | `MoveIntent`. |
| `Intents/PartyIntents.cs` | 16 | `PartyInviteIntent`, `PartyAcceptIntent`, `PartyDeclineIntent`, `PartyLeaveIntent`. |
| `Intents/ProgressionIntents.cs` | 7 | `AddPointIntent`. |
| `Intents/ShopIntents.cs` | 14 | `ShopBuyIntent`, `ShopSellIntent`, `ShopCloseIntent`. |
| `Intents/TradeIntents.cs` | 42 | `TradeInviteIntent`, `TradeAcceptIntent`, `TradeDeclineIntent`, `TradeLeaveIntent`, `TradeOfferIntent`, `TradeOfferStateIntent`, `TradeCommitIntent`, plus the `TradeCommitItem` payload record. |
| `Intents/XpShareIntent.cs` | 7 | `XpShareIntent`. |

All intent records are `[MemoryPackable] public sealed partial record`, including the two that are never transported (`XpShareIntent`, `TradeCommitIntent`).

### Spatial/ — index and pathfinding

| File | Lines | Responsibility |
|---|---|---|
| `Spatial/ChunkGrid.cs` | 113 | 32×32-tile chunk index; `Add`/`Move`/`Remove`; chunk queries; static tile-blocking lookups from `Map`; static `FindAt<T>`. |
| `Spatial/Pathfinder.cs` | 107 | 4-neighbour A* over tile blocking, returning a direction list. |

### Spawners/ — component composition

| File | Lines | Responsibility |
|---|---|---|
| `Spawners/NpcSpawner.cs` | 67 | Composes an NPC entity from `MapNpc` + `Npc` definition; picks a fixed or random walkable tile. |
| `Spawners/PlayerSpawner.cs` | 121 | Composes a player entity from a saved `Character` (one overload) or from a `Class` + name/gender/texture (new-character overload). |
| `Spawners/GroundItemSpawner.cs` | 23 | Composes a ground-item entity. |

### Formulas/ — pure arithmetic

| File | Lines | Responsibility |
|---|---|---|
| `Formulas/CombatFormulas.cs` | 16 | `BaseDamage`, `BaseDefense`, `NetDamage`. |
| `Formulas/LevelingFormulas.cs` | 30 | `ExperienceNeeded`, `PartyXpWeight`. |
| `Formulas/VitalFormulas.cs` | 36 | `MaxVital`, `VitalRegeneration`. |

### Root

| File | Lines | Responsibility |
|---|---|---|
| `ComponentTypes.cs` | 30 | `RegisterDefault()` — binds component CLR types to numeric wire tags in `CryBits.Protocol.Serialization.ComponentTypeRegistry`. |
| `SimulationConstants.cs` | 9 | Tick rate and three tick-count constants. |
| `Systems/ISimulationSystem.cs` | 8 | The single tick-stage interface. |

## 5. Core Types

### 5.1 `CryBits.Simulation.Core.World` (sealed partial class)

Two files: the composition root (`Core/World.cs`) and the entity API (`Core/World.Entity.cs`).

```csharp
public sealed partial class World
{
    public DefinitionCatalog Catalog { get; }
    public Dictionary<Guid, Map> MapDefs { get; } = [];
    public ChunkGrid SpatialGrid { get; set; } = new();   // settable: replaced by Clear()
    public long TickCount { get; set; }                    // used as the component version clock
    public EntityRegistry Entities { get; } = new();
    public WorldEvents Events { get; } = new();
    public DirtyTracking? Dirty { get; }

    public World(DefinitionCatalog catalog, bool enableDirtyTracking = true);
    private void SetupSpatialGrid();
}
```

`Catalog` is a reference to the shared definition store; `MapDefs` is a per-world `Guid → Map` index that the Host fills at startup (`src/CryBits.Host/Core/WorldInitializer.cs:10-16`) and that spawners consult before touching entities.

The constructor has one side effect beyond field assignment: `SetupSpatialGrid()` registers three component observers on the freshly created `Events` hub (`src/CryBits.Simulation/Core/World.cs:23-34`). The returned `IDisposable`s are discarded, so these subscriptions live for the lifetime of the `World` and cannot be removed through the public API.

Entity API (`src/CryBits.Simulation/Core/World.Entity.cs`):

```csharp
public IEnumerable<EntityId> All { get; }                      // delegates to Entities.All
public EntityId Create();                                       // Entities.Create()
public bool IsAlive(EntityId id);                               // Entities.All.Contains(id)
public T? Get<T>(EntityId id) where T : class;
public bool Has<T>(EntityId id) where T : class;
public bool Has(EntityId id, Type type);
public void Set<T>(EntityId id, T component) where T : class;   // forwards to Set(id, (object)component)
public void Update<T>(EntityId id, Func<T, T> transform) where T : class;
public void Set(EntityId id, object component);
public void Remove<T>(EntityId id) where T : class;
public void Remove(EntityId id, Type type);
public void DestroyWhere(Func<EntityId, bool> predicate);
```

Plus, from `Core/World.cs`:

```csharp
public EntityId? FindPlayer(string name);   // linear scan filtered by PlayerTag, matched on PlayerAppearance.Name
public void Destroy(EntityId id);
public void Clear();                        // Entities.Clear(); SpatialGrid = new ChunkGrid();
public SpawnBuilder SpawnBuilder();
```

**`Set` — the only write path that raises events.**

```csharp
public void Set(EntityId id, object component)
{
    if (!IsAlive(id)) return;                                   // implicit dead-entity guard
    var type = component.GetType();                             // RUNTIME type, not typeof(T)
    var oldValue = Entities.Get(id, type);
    Entities.Set(id, type, component, TickCount);
    Dirty?.Mark(id);                                            // unconditional
    if (oldValue == null)
        Events.Raise(this, id, type, null, component, ComponentAction.Added);
    else if (!Equals(oldValue, component))
        Events.Raise(this, id, type, oldValue, component, ComponentAction.Changed);
}
```
(`src/CryBits.Simulation/Core/World.Entity.cs:43-56`)

Three consequences follow directly from this body:

1. **The storage key is the runtime type.** The generic `Set<T>` immediately boxes and delegates to the `object` overload (`:32-35`), so a component is always stored under `component.GetType()`. Because every component is `sealed`, `GetType()` and `typeof(T)` agree in practice, but `Get<T>`/`Has<T>`/`Remove<T>` key on `typeof(T)` (`:17-30`, `:58-68`), so the two halves of the API are only consistent for exact types.
2. **Change detection is `object.Equals`, i.e. record structural equality.** `Equals` is called on the *old* value with the new one as argument. For records whose members are all scalars, this is field-by-field value equality. For records holding arrays or lists — `AttributesComponent.Values`, `InventoryState.Slots`, `EquipmentState.Slots`, `HotbarState.Slots`, `XpShareComponent.Recipients`, `PathFollow.Steps` — the collection member is compared **by reference**. Two `InventoryState` instances built from two distinct arrays holding identical contents are therefore *not* equal and always raise `Changed`; conversely two instances sharing one mutated array *are* equal and raise nothing.
3. **Dirty marking is not conditional.** `Dirty?.Mark(id)` runs before the equality branch, so a no-op `Set` (same value) marks the entity dirty while raising no component event. The replication encoder filters by component version afterwards, so this does not resend unchanged components.

**`Set` to a dead entity is silently dropped** — no exception, no log, no event. `EntityRegistry.Set` repeats the same guard (`src/CryBits.Simulation/Core/EntityRegistry.cs:49`). Callers cannot distinguish "written" from "entity already gone".

**`Remove`** fetches the old value first, removes from the registry, and raises `Removed` only if a component existed. The registry removal happens **before** the raise, so during a `Removed` callback `world.Has<T>(id)` is already `false` for `T` (relevant to tag filters, see §5.3).

**`Update<T>`** is a read-transform-write helper: if the component is absent it does nothing (no event, no dirty mark); otherwise it calls `Set` with the transformed value. It is the dominant mutation idiom in the system layer.

**`Destroy`** (`src/CryBits.Simulation/Core/World.cs:49-55`):

```csharp
foreach (var (type, value) in Entities.GetAllComponents(id))
    Events.Raise(this, id, type, value, null, ComponentAction.Removed);
SpatialGrid.Remove(id);
Entities.Destroy(id);
```

The entity is still in `_aliveEntities` while every `Removed` event fires, so observers see a fully populated entity; the spatial-grid `OnRemoved<Position>` handler and the explicit `SpatialGrid.Remove(id)` both run (the second is a no-op because the first already cleared `_entityChunk`). `Destroy` is not guarded by `IsAlive`; destroying an already-dead id yields zero components and a no-op registry call.

**`Clear`** empties the registry and *replaces* the grid instance. It does not reset `TickCount`, and it does not reset `EntityRegistry._nextId` (see §5.2).

### 5.2 `CryBits.Simulation.Core.EntityRegistry` (sealed class)

```csharp
private readonly HashSet<EntityId> _aliveEntities = [];
private readonly Dictionary<Type, Dictionary<EntityId, object>> _components = [];
private readonly Dictionary<Type, Dictionary<EntityId, long>> _componentVersions = [];
private readonly Dictionary<Type, Dictionary<EntityId, long>> _removalVersions = [];
private long _nextId = 1;

public EntityId Create();
public void Destroy(EntityId id);
public void Clear();
public IEnumerable<EntityId> All => _aliveEntities;

public void Set(EntityId id, Type type, object component, long currentTick);
public void Set<T>(EntityId id, T component, long currentTick) where T : class;
public object? Get(EntityId id, Type type);
public T? Get<T>(EntityId id) where T : class;
public bool Has(EntityId id, Type type);
public bool Has<T>(EntityId id) where T : class;
public void Remove(EntityId id, Type type, long currentTick);
public void Remove<T>(EntityId id, long currentTick) where T : class;
public long GetVersion(EntityId id, Type type);
public long GetRemovalVersion(EntityId id, Type type);
public IEnumerable<(Type Type, object Value)> GetAllComponents(EntityId id);
public IEnumerable<(Type Type, long RemovalVersion)> GetRemovals(EntityId id);
```

**Storage layout.** Four parallel dictionaries, all outer-keyed by component `Type`, all inner-keyed by `EntityId`:

```
_components          Type ──▶ EntityId ──▶ object            (the component instance)
_componentVersions   Type ──▶ EntityId ──▶ long              (tick of last Set)
_removalVersions     Type ──▶ EntityId ──▶ long              (tick of last Remove; 0 for Destroy)
_aliveEntities       HashSet<EntityId>                       (flat membership)
```

This is a **sparse, type-keyed store**, not an archetype store: there is no per-archetype column array, no chunk iteration, and consequently **no structural-change bookkeeping**. Adding or removing a component is a dictionary insert/remove on a single type's inner map, independent of every other type. Iteration is always either "all entities" (`All`) followed by `Has<T>` checks, or "run a `Dictionary.Keys` view".

```
                   ┌───────────────────────── _components ─────────────────────────┐
Type key           │                                                                 │
┌──────────────┐   │   ┌─────────────────────────────────────────────────────┐       │
│ typeof(Pos)  │──▶│   │ EntityId(1) → Position   EntityId(2) → Position ... │       │
├──────────────┤   │   └─────────────────────────────────────────────────────┘       │
│ typeof(Vitals│──▶│   ┌─────────────────────────────────────────────────────┐       │
├──────────────┤   │   │ EntityId(1) → Vitals     EntityId(3) → Vitals   ... │       │
│ typeof(Play..│──▶│   └─────────────────────────────────────────────────────┘       │
└──────────────┘   └─────────────────────────────────────────────────────────────────┘
        ▲
        │  one dictionary per component Type — created lazily on first Set of that Type
        │
   _componentVersions[typeof(Pos)][EntityId(1)] = 1234     ← tick of the last write
   _removalVersions [typeof(Pos)][EntityId(9)] = 1250      ← tick of the last removal

   _aliveEntities = { EntityId(1), EntityId(2), EntityId(3), ... }   (ids only, no data)

   EntityId(1) has Position + Vitals; EntityId(2) has Position; EntityId(3) has Vitals.
   No component set is materialised; "what is entity 1" is answered by scanning the
   type keys (GetAllComponents).
```

**Id allocation.** `Create()` returns `new EntityId(_nextId++)` and adds it to `_aliveEntities` (`:12-17`). There is no free list, no generation counter, and no id reuse: ids increase monotonically for the process lifetime. `Clear()` empties all four collections but does **not** reset `_nextId` (`:36-42`), so ids remain unique across world resets. An `EntityId` is therefore a stable, non-recycling handle; a stale id can never alias a new entity, at the cost of unbounded growth of the `long`.

**Version semantics.** `Set` writes `currentTick` into `_componentVersions[type][id]` on *every* call — it is last-write-wins, not monotonic with respect to previous entries, and it also removes any removal marker for that pair (`:65-67`). `Remove` deletes the version entry and writes `currentTick` into `_removalVersions[type][id]` (`:97-112`). `GetVersion`/`GetRemovalVersion` return `0` when no entry exists (`:119-131`), so `0` is indistinguishable from "removed at tick 0".

**Who consumes the versions.** Only the Host replication encoder:

| Read | Site | Effect |
|---|---|---|
| `GetVersion(entityId, type)` | `src/CryBits.Host/Replication/DeltaEncoder.cs:42` | For an entity the observer already knows, skip any component whose version `<= observer.LastAckedTick`. |
| `GetRemovals(entityId)` | `src/CryBits.Host/Replication/DeltaEncoder.cs:50-55` | Emit `RemovedTags` for component types whose removal version is newer than the acknowledged tick. |

`GetRemovalVersion` (singular) has no callers in the repository — it is defined at `src/CryBits.Simulation/Core/EntityRegistry.cs:126` and referenced nowhere else.

**Destruction bookkeeping.** `Destroy` removes the id from `_aliveEntities` first, then walks every type key and removes the entity's component, dropping its version entry and writing `_removalVersions[type][id] = 0` (`:19-34`). Because the value written is the literal `0`, a whole-entity destruction never produces per-component removal deltas that pass the `> LastAckedTick` filter; entity disappearance is instead communicated through the encoder's `RemovedEntities` list, which is derived from interest management, not from these versions (`src/CryBits.Host/Replication/DeltaEncoder.cs:62-67`). The `_removalVersions` entries for destroyed entities are never deleted (only a later `Set` for the same type+id clears them), so the dictionary retains one `long` per destroyed (entity, type) pair for the lifetime of the world.

`All` returns the live `HashSet<EntityId>` (typed as `IEnumerable<EntityId>`), and `GetAllComponents`/`GetRemovals` are `yield` iterators over `Dictionary.Keys`, so any mutation of the same dictionaries during enumeration invalidates the iterator.

### 5.3 `CryBits.Simulation.Core.WorldEvents` (sealed class)

```csharp
internal enum ComponentAction { Added, Changed, Removed }

public sealed class WorldEvents
{
    private readonly Dictionary<Type, List<IComponentSubscription>> _subs = [];
    public ComponentObserver<T> On<T>() where T : class;
    internal IDisposable Register<T>(EntityId? entityFilter, Type? tagFilter,
        Action<ComponentAdded<T>>? onAdded,
        Action<ComponentChanged<T>>? onChanged,
        Action<ComponentRemoved<T>>? onRemoved) where T : class;
    internal void Unregister(IComponentSubscription sub);
    internal void Raise(World world, EntityId entity, Type type, object? oldValue, object? newValue,
        ComponentAction action);
}

public sealed class ComponentObserver<T> where T : class
{
    public ComponentObserver<T> Entity(EntityId id);
    public ComponentObserver<T> With<Tag>() where Tag : class;
    public IDisposable OnAdded(Action<ComponentAdded<T>> handler);
    public IDisposable OnChanged(Action<ComponentChanged<T>> handler);
    public IDisposable OnRemoved(Action<ComponentRemoved<T>> handler);
}
```

**Observer model.** `On<T>()` allocates a fresh, mutable `ComponentObserver<T>` builder holding the pending filters; `Entity(id)` and `With<Tag>()` mutate and return the same builder; each of `OnAdded`/`OnChanged`/`OnRemoved` performs one `Register` call and yields one `IDisposable`. There is one handler per subscription and one subscription per call — subscribing to all three actions means three entries in the list.

**Dispatch.** `Raise` looks up `_subs[type]` and iterates the list **in registration order, without snapshotting** (`src/CryBits.Simulation/Core/WorldEvents.cs:43-52`). For each subscription it evaluates `Matches` and then `Invoke`:

```csharp
public bool Matches(World world, EntityId entity)
{
    if (_entityFilter.HasValue && _entityFilter.Value != entity) return false;
    if (_tagFilter != null && !world.Has(entity, _tagFilter)) return false;
    return true;
}
```

Filters are evaluated **at raise time**, not at subscription time: the tag filter is a live `world.Has` query. Because `Set` stores before raising, a `Changed`/`Added` callback sees the new component present; because `Remove` deletes before raising, a `Removed` callback sees the removed type absent — a `With<Tag>()` filter on the very type being removed therefore never matches on removal.

Dispatch is fully synchronous and re-entrant: `Raise` is called from inside `Set`/`Remove`, so a handler that writes a component recurses into `Set` → `Raise` → handler. Exceptions thrown by a handler propagate out of `Set` into whichever system called it. Subscribing or disposing inside a handler mutates the `List` being enumerated.

```
World.Set(id, component)
   ├─ !IsAlive(id) ─────────────────────────────▶ return (silent, no log, no event)
   ├─ type   = component.GetType()                    ← runtime type, not typeof(T)
   ├─ old    = Entities.Get(id, type)
   ├─ Entities.Set(id, type, component, TickCount)    ← STORE HAPPENS FIRST
   ├─ Dirty?.Mark(id)                                 ← unconditional
   └─ raise:  old == null            → Added
              !Equals(old, component) → Changed
              otherwise               → nothing

World.Remove<T>(id) / World.Remove(id, Type)
   ├─ !IsAlive(id) ─────────────────────────────▶ return
   ├─ old = Get(...)
   ├─ Entities.Remove(...)                            ← STORE CHANGES FIRST
   └─ old != null ──────────────────────────────▶ raise Removed

WorldEvents.Raise(world, entity, type, old, new, action)
   └─ _subs[type] : List<IComponentSubscription>      ← live list, registration order
        for each sub:
          Matches(world, entity)?
            ├─ entityFilter.HasValue && entityFilter != entity → skip
            └─ tagFilter != null && !world.Has(entity, tagFilter) → skip
          Invoke(...)                                   ← synchronous, caller's thread
            ├─ Added   → onAdded  (ComponentAdded<T>   { Entity, Component })
            ├─ Changed → onChanged(ComponentChanged<T> { Entity, Component, Previous })
            └─ Removed → onRemoved(ComponentRemoved<T> { Entity, Previous })

World.Destroy(id)
   ├─ for each (type, value) in Entities.GetAllComponents(id): Raise(Removed)  ← entity still alive
   ├─ SpatialGrid.Remove(id)
   └─ Entities.Destroy(id)                                                    ← removal version = 0
```

**Subscription lifetime.** `ComponentSubscription<T>.Dispose()` calls `owner.Unregister(this)`, which scans every type list and removes the first match (`:36-41`, `:99`). Nothing in the project disposes the three subscriptions created by the `World` constructor; client view models keep their `IDisposable`s in fields and dispose them explicitly (for example `StatsViewModel` at `src/CryBits.Client/UI/Game/ViewModels/StatsViewModel.cs:26-32`, `:54-58`).

`With<Tag>()` is not restricted to tags declared in `CryBits.Simulation` — the filter is an arbitrary `world.Has(entity, typeof(Tag))`, and client view models pass client-only components such as `LocalPlayerTag` (`StatsViewModel.cs:27`).

**Spatial-grid integration (ordering/coupling fact).** The `World` constructor wires the grid to exactly three `Position` observers:

| Filter | Action | Handler |
|---|---|---|
| `On<Position>().OnAdded` | `ComponentAction.Added` | `SpatialGrid.Add(e.Entity, e.Component.X, e.Component.Y)` (`src/CryBits.Simulation/Core/World.cs:28-29`) |
| `On<Position>().OnChanged` | `ComponentAction.Changed` | `SpatialGrid.Move(e.Entity, e.Previous.X, e.Previous.Y, e.Component.X, e.Component.Y)` (`:30-31`) |
| `On<Position>().OnRemoved` | `ComponentAction.Removed` | `SpatialGrid.Remove(e.Entity)` (`:32-33`) |

Consequences that a restructurer must preserve:

- The grid is maintained **exclusively** as a side effect of `World.Set`/`World.Remove`/`World.Destroy` on `Position`. Any write that bypasses `World` and calls `world.Entities.Set(...)` directly leaves the grid stale — `EntityRegistry` is a public property.
- `OnChanged` fires for any `Position` inequality, including a change of `Direction` alone (`Position` is a four-field value record). A pure turn therefore calls `ChunkGrid.Move` with identical old/new coordinates, which returns immediately because both map to the same chunk (`src/CryBits.Simulation/Spatial/ChunkGrid.cs:28-36`).
- The handler dereferences `SpatialGrid` through the `World` instance on every call, so `Clear()` replacing the grid instance is observed by the still-registered handlers.
- `InterestManager` captures `world.SpatialGrid` into a field at construction (`src/CryBits.Host/Replication/InterestManager.cs:10`), so it keeps pointing at the pre-`Clear()` instance.

### 5.4 `Tick`, `TickPipeline`, `ISimulationSystem`

```csharp
public sealed record Tick(long TickNumber, IntentBuffer Intents, EventBuffer Events);

public interface ISimulationSystem { void Execute(World world, Tick tick); }

public sealed class TickPipeline
{
    private readonly List<ISimulationSystem> _systems = [];
    public TickPipeline AddSystem(ISimulationSystem system) { _systems.Add(system); return this; }
    public void Execute(World world, Tick tick) { foreach (var system in _systems) system.Execute(world, tick); }
}
```

`TickPipeline` has no phases, no priority numbers, no dependency declaration, no enable/disable, no exception handling, and no way to inspect or reorder systems after `AddSystem`. Execution order **is** list insertion order. The concrete order is chosen in one place, `HostPipelineBuilder.Build` (see §6.2). `Tick` instances are created fresh each tick; buffers are never pooled or reused across ticks.

### 5.5 `CommandBuffer` (sealed class)

```csharp
public sealed class CommandBuffer(World world)
{
    private readonly List<Action<World>> _commands = [];
    public EntityId Create();                                             // IMMEDIATE
    public void Set<T>(EntityId id, T component) where T : class;         // deferred
    public void Update<T>(EntityId id, Func<T, T> transform) where T : class;  // deferred
    public void Remove<T>(EntityId id) where T : class;                   // deferred
    public void Remove(EntityId id, Type type);                           // deferred
    public void Destroy(EntityId id);                                     // deferred
    public void Flush();                                                  // run all, then Clear
}
```

Verified semantics:

- **`Create()` is immediate** (`src/CryBits.Simulation/Core/CommandBuffer.cs:7-10`): it calls `world.Create()` and returns a live `EntityId`. This is deliberate — deferred commands need an id to target. It is the only non-deferred member.
- `Set`/`Remove`/`Destroy` capture the arguments in a closure and append to `_commands`. `Set` captures the **component reference**, not a clone.
- `Update` captures only the transform and re-reads the component at flush time (`:17-25`), so it composes with earlier commands in the same buffer.
- `Flush` executes the closures in insertion order against the world instance captured by the primary constructor, then clears the list (`:42-47`). There is no re-entrancy guard: a nested `Flush` inside a command would clear the list being iterated.
- The buffer is a plain object with no tick association; a caller that forgets `Flush` discards the commands silently.

Callers: `PathFollowSystem` (`src/CryBits.Simulation/Systems/Movement/PathFollowSystem.cs:18`), `VitalsRegenSystem` (`.../Regeneration/VitalsRegenSystem.cs:19`), `GroundItemSystem` (`.../Inventory/GroundItemSystem.cs:12`), and client-side `SnapshotApplier`/`FadeSystem`/`DamageDecaySystem`/`WeatherSimulationSystem`.

### 5.6 `IntentBuffer`, `EventBuffer`, `DirtyTracking`, `EntityId`

```csharp
public sealed class IntentBuffer
{
    private readonly List<Intent> _items = [];
    public IReadOnlyList<Intent> All => _items;
    public void Enqueue(Intent intent) => _items.Add(intent);
    public void Clear() => _items.Clear();
}

public sealed class EventBuffer
{
    private readonly List<SimEvent> _events = [];
    public IReadOnlyList<SimEvent> Events => _events;
    public void Emit(SimEvent ev) => _events.Add(ev);
    public void Clear() => _events.Clear();
}

public sealed class DirtyTracking
{
    private readonly HashSet<EntityId> _dirty = [];
    public void Mark(EntityId id) => _dirty.Add(id);
    public IReadOnlySet<EntityId> All => _dirty;
    public void Clear() => _dirty.Clear();
}

[MemoryPackable] public readonly partial record struct EntityId(long Value);
```

All three are unguarded single-threaded collections exposed through read-only *interfaces* over live mutable objects. Neither buffer deduplicates, sorts, or limits size.

### 5.7 `SpawnBuilder` (in `Core/World.cs`)

```csharp
public sealed class SpawnBuilder(World world)
{
    public EntityId Id { get; } = world.Create();     // entity exists before any With()
    public SpawnBuilder With<T>(T component) where T : class { world.Set(Id, component); return this; }
}
```

`SpawnBuilder` is a plain fluent facade: the entity is created in the property initializer, and each `With` performs an immediate `World.Set` that raises `Added` events in call order. There is no `Build()`, no validation, and no rollback — an abandoned builder leaves a live entity with partial components. Used by client spawners only (`src/CryBits.Client/Spawners/*.cs`).

### 5.8 `ChunkGrid` (sealed class) and `Pathfinder` (static class)

Detailed in §6.5 and §6.6.

### 5.9 Formulas

```csharp
public static short CombatFormulas.BaseDamage(short strength, short weaponDamage) => (short)(strength + weaponDamage);
public static short CombatFormulas.BaseDefense(short resistance) => resistance;
public static short CombatFormulas.NetDamage(short attackerDamage, short victimDefense)
    => (short)Math.Max(0, attackerDamage - victimDefense);
public static int  LevelingFormulas.ExperienceNeeded(short level) => 50 * level * (level + 1);
public static double LevelingFormulas.PartyXpWeight(int levelDifference);
public static short VitalFormulas.MaxVital(Vital vital, short baseVital, short vitality, short intelligence, short level);
public static short VitalFormulas.VitalRegeneration(Vital vital, short maxVital, short vitality, short intelligence);
```

Exact arithmetic is tabulated in §7.4.

## 6. Execution Model / Control Flow

### 6.1 Entry point and thread model

| Step | Code | Note |
|---|---|---|
| 1 | `TickDriver.MainAsync` creates `new PeriodicTimer(1000.0 / SimulationConstants.TicksPerSecond)` → 50 ms (`src/CryBits.Host/Scheduling/TickDriver.cs:12`) | One background task per host |
| 2 | loop calls `host.Tick()`, catching and logging any exception (`:13-21`) | A throwing system aborts the rest of that tick; the loop continues |
| 3 | `WorldHost.Tick()`: `Simulation.TickCount++`, `new Tick(TickCount, new IntentBuffer(), new EventBuffer())`, `CurrentTick = tick` (`src/CryBits.Host/Core/WorldHost.cs:47-49`) | Buffers are per-tick |
| 4 | `Transport.Poll()` (`:51`) | Network handlers run **here**, inside the tick, before the pipeline, and may mutate the `World` directly |
| 5 | `IntentFunnel.Drain()` then enqueue every intent into `tick.Intents` (`:53-55`) | Funnel is the only lock-protected object (`src/CryBits.Host/Ingress/IntentFunnel.cs:7`) |
| 6 | `Pipeline.Execute(Simulation, tick)` (`:56`) | Sequential, same thread |
| 7 | `CurrentTick = null` (`:58`) | Emitting to `host.CurrentTick?.Events` outside steps 3–6 drops the event |

The `World` is single-threaded: only the tick task touches it. `IntentFunnel` exists in the ingress layer precisely so that network-thread handlers can hand off intents under a `Lock` (`.NET 9 `System.Threading.Lock`).

### 6.2 Pipeline order (authoritative side)

`HostPipelineBuilder.Build` (`src/CryBits.Host/HostPipelineBuilder.cs:19-36`), in order:

| # | System | Reads | Writes / emits | Interval gate |
|---|---|---|---|---|
| 1 | `VitalsRegenSystem` | `Vitals`, `AttributesComponent` | `Vitals` via `CommandBuffer` | every `RegenIntervalTicks` = 100 ticks (`Systems/Regeneration/VitalsRegenSystem.cs:16`) |
| 2 | `NpcBrainSystem` | `NpcTag`, `NpcState`, `PathFollow`, `Vitals`, `SpatialGrid` | `NpcState.TargetId`, `PathFollow`, enqueues `MoveIntent`/`AttackIntent`, emits `ChatMessageEvent` (say message) | every `TicksPerSecond/2` = 10 ticks (`Systems/Npc/NpcBrainSystem.cs:23`) |
| 3 | `PathFollowSystem` | `PathFollow` | enqueues `MoveIntent`, advances `NextIndex`, removes completed `PathFollow` | every 10 ticks (`Systems/Movement/PathFollowSystem.cs:15`) |
| 4 | `MovementSystem` | `MoveIntent` | `Position` (direction + tile), emits `PlayerStartedMovingEvent` | none |
| 5 | `CombatSystem` | `AttackIntent` | clears all `AttackHit`, writes `AttackCooldown`, `Vitals`, `AttackHit`, emits `CombatAttackEvent`/`PlayerDiedEvent`/`NpcDiedEvent`/`NpcAttackedEvent`/`ChatMessageEvent` | none |
| 6 | `AggroSystem` | `CombatAttackEvent` | `NpcState.TargetId` | none |
| 7 | `LevelingSystem` | `AddPointIntent`, `XpShareIntent`, `XpAwardedEvent`, `PlayerDiedEvent`, `NpcDiedEvent` | `LevelComponent`, `AttributesComponent`, `XpShareComponent` | none |
| 8 | `DeathSystem` | `PlayerDiedEvent`, `NpcDiedEvent` | `Vitals`, `Position`, `MapLoadingTag`, destroys NPC entity; emits `PlayerWarpedEvent`, `LootDroppedEvent` | none |
| 9 | `EquipmentSystem` | `EquipmentRemoveIntent`, `ItemUsedEvent` | `EquipmentState`, `AttributesComponent`; emits `ItemEquippedEvent`, `ItemTakenEvent` | none |
| 10 | `InventorySystem` | `CollectItemIntent`, `DropItemIntent`, `InventoryUseIntent`, `InventorySwapIntent`, `TradeCommitIntent`, `ItemUsedEvent{DirectUse}`, `ItemTakenEvent`, `ItemGivenEvent`, `ItemEquippedEvent` | `InventoryState`, `HotbarState`, `Vitals`; emits `InventorySwappedEvent`, `LootDroppedEvent`, `ItemUsedEvent`, `XpAwardedEvent`, `PlayerDiedEvent`, `ChatMessageEvent` | none |
| 11 | `GroundItemSystem` | `LootDroppedEvent` | spawns/destroys ground-item entities via `CommandBuffer` | none |
| 12 | `HotbarSystem` | `HotbarAddIntent`, `HotbarSwapIntent`, `HotbarUseIntent`, `InventorySwappedEvent` | `HotbarState`; emits `ItemUsedEvent{DirectUse=true}` | none |
| 13 | `ShopSystem` | `ShopBuyIntent`, `ShopSellIntent`, `ShopCloseIntent`, `PlayerStartedMovingEvent`, `PlayerWarpedEvent`, `NpcAttackedEvent` | `ShopState`; emits `ItemTakenEvent`, `ItemGivenEvent`, `ChatMessageEvent` | none |
| 14 | `ChatSystem` | `ChatMessageIntent` | emits `ChatMessageEvent` to recipients | none |
| 15 | `NpcRespawnSystem` | `NpcDiedEvent` | schedules and executes `NpcSpawner.Spawn` | none |
| 16 | `DeltaReplicator` (Host, implements `ISimulationSystem`) | `world.Dirty`, `tick.Events` | sends delta packets, runs `EventFanout`, clears `Dirty` | none |

Three interval gates (`VitalsRegenSystem`, `NpcBrainSystem`, `PathFollowSystem`) are implemented as `private long _lastTick` fields compared against `tick.TickNumber`; they are per-system instance state, not part of the `Tick`.

### 6.3 Tick data flow

```
                      ┌──────────────────── tick N (50 ms) ────────────────────┐
                      │                                                        │
                      │ Transport.Poll()                                       │
                      │   packets → IntentIngress → IntentFunnel.Submit(lock)  │
                      │   packets → CharacterService / ContentService          │
                      │              → world.Destroy / Set / Remove            │
                      │                (immediate, before the pipeline)        │
                      └───────────────────────────┬────────────────────────────┘
                                                  │ drain funnel
                                                  ▼
                              Tick { TickNumber, Intents[], Events[] }
                                                  │
                      ┌───────────────────────────▼────────────────────────────┐
                      │ TickPipeline.Execute(world, tick)                      │
                      │ 16 stages, insertion order, single thread              │
                      │                                                        │
                      │  stage k ──reads──▶ tick.Intents  (items from k' < k)  │
                      │     │            ◀──writes── (items for k' > k)        │
                      │     │                                                  │
                      │     ├──reads──▶ tick.Events       (items from k' < k)  │
                      │     │            ◀──writes── (items for k' > k)        │
                      │     │                                                  │
                      │     └──▶ World.Set / Remove / Destroy                  │
                      │             ├──▶ EntityRegistry (sparse, versioned)    │
                      │             ├──▶ WorldEvents.Raise → ComponentObserver │
                      │             │        (ChunkGrid, client UI)            │
                      │             └──▶ Dirty.Mark                            │
                      │                                                        │
                      │  stage 16: DeltaReplicator                             │
                      │    ├─ Dirty → InterestManager → DeltaEncoder → packets │
                      │    └─ Events → EventFanout → chat / map-data packets   │
                      └────────────────────────────────────────────────────────┘
```

### 6.4 Same-tick propagation rules

Because both buffers are plain lists carried on the `Tick` and iterated by each stage, a stage sees every intent/event produced by **earlier** stages of the same tick and never sees items produced by **later** stages (those are seen on the next tick, because the next tick allocates new buffers).

| Produced by (stage) | Item | Consumed same tick? |
|---|---|---|
| `NpcBrainSystem` (2) | `MoveIntent` | yes — `MovementSystem` (4) |
| `NpcBrainSystem` (2) | `AttackIntent` | yes — `CombatSystem` (5) |
| `PathFollowSystem` (3) | `MoveIntent` | yes — `MovementSystem` (4), because stage 3 precedes stage 4 |
| `CombatSystem` (5) | `CombatAttackEvent` | yes — `AggroSystem` (6) |
| `CombatSystem` (5) | `NpcDiedEvent` / `PlayerDiedEvent` | yes — `LevelingSystem` (7), `DeathSystem` (8), `NpcRespawnSystem` (15) |
| `NpcBrainSystem` (2) / `CombatSystem` (5) | `NpcAttackedEvent` | yes — `ShopSystem` (13) |
| `MovementSystem` (4) | `PlayerStartedMovingEvent` | yes — `ShopSystem` (13) |
| `DeathSystem` (8) | `LootDroppedEvent` | yes — `GroundItemSystem` (11) |
| `DeathSystem` (8) | `PlayerWarpedEvent` | yes — `ShopSystem` (13), `EventFanout` (16) |
| `InventorySystem` (10) | `LootDroppedEvent` | yes — `GroundItemSystem` (11) |
| `InventorySystem` (10) | `InventorySwappedEvent` | yes — `HotbarSystem` (12) |
| `EquipmentSystem` (9) | `ItemTakenEvent`, `ItemEquippedEvent` | yes — `InventorySystem` (10) |
| `ShopSystem` (13) | `ItemTakenEvent`, `ItemGivenEvent` | **no** — `InventorySystem` is stage 10; applied next tick |
| `HotbarSystem` (12) | `ItemUsedEvent{DirectUse=true}` | **no** — `InventorySystem` (10) and `EquipmentSystem` (9) already ran |
| `InventorySystem` (10) | `XpAwardedEvent` | **no** — `LevelingSystem` is stage 7 |
| `InventorySystem` (10) | `PlayerDiedEvent` (potion with 0 HP) | **no** — `LevelingSystem` (7) and `DeathSystem` (8) already ran |

### 6.5 Spatial index: `ChunkGrid`

```csharp
public const int ChunkSize = 32;
public static ChunkCoord FromPosition(int tileX, int tileY);
public void Add(EntityId entity, int tileX, int tileY);
public void Move(EntityId entity, int oldX, int oldY, int newX, int newY);
public void Remove(EntityId entity);
public IEnumerable<EntityId> GetEntities(ChunkCoord chunk);
public IEnumerable<EntityId> GetEntities(IEnumerable<ChunkCoord> chunks);
public HashSet<ChunkCoord> GetNeighborhood(ChunkCoord center, int radius = 2);
public static bool IsTileBlocked(Map map, int x, int y);
public static bool IsTileBlocked(World world, Guid mapId, int x, int y);
public static EntityId? FindAt<T>(World world, Guid mapId, int x, int y) where T : class;
```

**Coordinate math.** `FromPosition` computes floor division by 32, handling negatives explicitly rather than relying on C# truncation (`src/CryBits.Simulation/Spatial/ChunkGrid.cs:14-17`):

```
chunkX = x >= 0 ? x / 32 : (x - 31) / 32      (likewise for y)
```

Tile `(x,y)` therefore belongs to chunk `(floor(x/32), floor(y/32))`; the local offset used by `IsTileBlocked` is `x - chunk.X * 32` (`:87-88`).

**State.** `Dictionary<ChunkCoord, HashSet<EntityId>> _chunks` and the reverse `Dictionary<EntityId, ChunkCoord> _entityChunk` (`:9-10`). There is one grid per `World`, not one per map: entities on different maps share bucket space, and every consumer is responsible for filtering by `Position.MapId` afterwards.

**Mutation.**

| Operation | Behaviour |
|---|---|
| `Add` | Creates the bucket if absent, adds the id, overwrites `_entityChunk[entity]` (`:19-26`). It does **not** remove the id from a previously recorded chunk, so `Add` for an entity that moved is only safe if `Move` was not used. |
| `Move` | If old and new map to the same `ChunkCoord`, returns immediately; otherwise removes from the old bucket, adds to the new one, updates `_entityChunk` (`:28-36`). |
| `Remove` | Looks up `_entityChunk`; if present, removes from the bucket and the reverse map (`:38-45`). Removing an unknown entity is a no-op. |
| Empty buckets | Deleted when their last member leaves (`:69-76`). |

**When a `Position` is removed or the entity is destroyed**, the `OnRemoved<Position>` handler calls `Remove`; `World.Destroy` additionally calls it directly (`src/CryBits.Simulation/Core/World.cs:53`). An entity that never had a `Position` never appears in the grid, and `FindAt` skips entities without one (`:106-107`).

**Query surface.** There is no radius-in-tiles query and no rectangle query. The only spatial queries are: a single chunk, a set of chunks (`SelectMany`), and `GetNeighborhood(center, radius)`, which materialises a `HashSet<ChunkCoord>` of the `(2r+1)²` chunks centred on `center` (`:53-60`). With the default `radius = 2` that is 25 chunks, i.e. 160×160 tiles. `GetEntities` returns the live `HashSet` (typed `IEnumerable<EntityId>`) or an empty array.

**Tile blocking.** `IsTileBlocked(Map, x, y)` resolves the chunk in `map.Chunks`; a missing chunk or a `null` `Tiles` array is treated as blocked (`:83-86`), as is any local coordinate outside `[0,32)` (`:89-90`). Otherwise it returns `Tiles[localX, localY].IsBlocked`, which is `TileData.Attribute is BlockedTile` (`src/CryBits.Definitions/Maps/TileData.cs:15`). The `World` overload returns `true` when the map id is not in `world.MapDefs` (`:94-99`). There are no map bounds: coordinates outside the authored chunks are simply "blocked".

**Limits.** Bucket granularity is fixed at 32; the radius is a chunk count, not a tile distance, so AOI size is quantised to 32-tile steps; iteration of a bucket scans every entity in it; `FindAt<T>` scans the single chunk containing the target tile, then filters by exact tile, map id, and component presence (`:101-112`).

### 6.6 Pathfinding: `Pathfinder.FindPath`

```csharp
public static List<Direction>? FindPath(World world, Guid mapId, int startX, int startY,
    int goalX, int goalY, int maxRange = 20);
```

**Algorithm.** A* on the 4-connected tile lattice with a `PriorityQueue<(int X,int Y), int>` frontier, a `HashSet<(int,int)> closed` set, `Dictionary<(int,int),int> gScore`, and `Dictionary<(int,int),(int X,int Y)> cameFrom` (`src/CryBits.Simulation/Spatial/Pathfinder.cs:20-23`). Neighbour order is up, down, left, right (`:73-79`).

**Cost model.** Every step costs 1 (`tentativeG = currentG + 1`, `:51`). The heuristic is Manhattan distance (`:66-71`). The priority is `f = g + (int)(h * tieBreak)` with

```csharp
var maxSteps = maxRange * maxRange;
var tieBreak = 1.0 + (1.0 / (maxSteps + 1));   // 1.0025 for the default maxRange = 20
```
(`:25-28`). The multiplier makes the search slightly greedy toward the goal (favours lower `h` on equal `f`). Because `f` is an `int`, `h * tieBreak` is truncated toward zero.

**Blocking rules.**

- The goal tile itself is rejected up front if `ChunkGrid.IsTileBlocked` returns true (`:17-18`).
- Neighbours are rejected when blocked, **except** the goal (`:48`), which was already validated.
- Only static tile attributes are consulted. `CollidableTag` entities are **not** considered by the pathfinder, although `MovementSystem` refuses to step onto a tile occupied by a `CollidableTag` entity (`src/CryBits.Simulation/Systems/Movement/MovementSystem.cs:48`). A path can therefore be produced that the mover will refuse to follow.
- `startX == goalX && startY == goalY` returns an empty list (`:11-12`), not `null`.

**Budget and termination.** `currentG >= maxSteps` stops expanding a node (`:39-40`), so the effective path-length budget is `maxRange²` steps (400 with the default), not `maxRange`. Unreachable goals exhaust the frontier and return `null`. Duplicate frontier entries are handled by the `closed` set rather than decrease-key (`:35-36`).

**Output.** `Reconstruct` walks `cameFrom` from the goal back to the start, maps each delta to `Direction.Right/Left/Down/Up`, and reverses (`:81-106`). The result is the sequence of moves *after* the start tile, of length equal to the path length. Callers: `AggressiveBehavior` with the default range (`.../Behaviors/AggressiveBehavior.cs:35`) and `FleeBehavior` with `maxRange: 12` (`.../Behaviors/FleeBehavior.cs:28`), in both cases stored as a `PathFollow`.

Complexity: O(b^d) worst case, bounded here by `maxSteps` expansions × 4 neighbours, with a fresh set of dictionaries per call. There is no path cache and no reuse between entities.

## 7. Data Model

### 7.1 Component field reference

Every component is a `[MemoryPackable] public sealed partial record`, i.e. positional properties with `init` accessors plus a synthesized `EqualityContract`/`Equals`/`GetHashCode`/`ToString`. Scalars cannot be mutated after construction; collection members can.

| Component | Fields | Wire id | Notes |
|---|---|---|---|
| `Position` | `Guid MapId, int X, int Y, Direction Direction` | 1 | Only indexed component. Value equality on all four fields. |
| `PlayerTag` | — | 2 | 0-byte payload. |
| `NpcTag` | — | 3 | 0-byte payload. |
| `Vitals` | `short Hp, short Mp, short MaxHp, short MaxMp` | 4 | |
| `LevelComponent` | `short Level`, `int Experience = 0`, `short Points = 0` | 5 | Also exposes a get-only computed `ExpNeeded` that calls `LevelingFormulas.ExperienceNeeded(Level)` (`Components/LevelComponent.cs:9`). |
| `AttributesComponent` | `short[] Values` | 6 | Length = `(byte)Attribute.Count` = 5 for definition-derived entities. |
| `PlayerAppearance` | `string Name, Guid ClassId, short TextureNum, Gender Gender` | 7 | |
| `InventoryState` | `ItemSlot[] Slots` | 8 | Host/spawner-built arrays are `MaxInventory` = 30 long. `ItemSlot` is `[MemoryPackable] record struct (Guid ItemId, short Amount)`. |
| `EquipmentState` | `Guid[] Slots` | 9 | `(byte)Equipment.Count` = 5 slots (`Weapon, Armor, Helmet, Shield, Amulet`). |
| `HotbarState` | `HotbarSlot[] Slots` | 10 | `MaxHotbar` = 10. `HotbarSlot(SlotType Type, short Slot)` has **no** `[MemoryPackable]`. |
| `AttackCooldown` | `long NextAllowedTick = 0` | 11 | Semantically "tick of the last attack", read back with `+ AttackSpeedTicks`. |
| `NpcState` | `int Index, Guid NpcDefId, EntityId? TargetId = null` | 12 | `Index` is the `Map.Npc` list index. |
| `GroundItem` | `Guid ItemDefId, short Amount, long DespawnTick = -1` | 13 | `-1` means "never despawn". |
| `GroundItemTag` | — | 14 | |
| `ShopState` | `Guid? ShopId = null` | 15 | Presence toggles buy/sell handling and blocks attacking (`CombatSystem` line 38). |
| `XpShareComponent` | `List<EntityId> Recipients` | 16 | |
| `MapLoadingTag` | — | 19 | |
| `AttackHit` | `EntityId? VictimId, int VictimTileX = 0, int VictimTileY = 0` | 20 | Transient; removed from every entity at the start of `CombatSystem`. |
| `CollidableTag` | — | 21 | |
| `PathFollow` | `List<Direction> Steps, int NextIndex = 0` | *(none)* | Not `[MemoryPackable]`, not registered → never replicated; server-only NPC path state. |

### 7.2 Component type registry

`ComponentTypes.RegisterDefault()` binds CLR types to numeric tags in `CryBits.Protocol.Serialization.ComponentTypeRegistry`, a static pair of dictionaries (`src/CryBits.Protocol/Serialization/ComponentTypeRegistry.cs:5-15`). The **registry lives in Protocol**; the **registrations live in Simulation** (`src/CryBits.Simulation/ComponentTypes.cs:8-29`).

| Tag | Component |
|---|---|
| 1 | `Position` |
| 2 | `PlayerTag` |
| 3 | `NpcTag` |
| 4 | `Vitals` |
| 5 | `LevelComponent` |
| 6 | `AttributesComponent` |
| 7 | `PlayerAppearance` |
| 8 | `InventoryState` |
| 9 | `EquipmentState` |
| 10 | `HotbarState` |
| 11 | `AttackCooldown` |
| 12 | `NpcState` |
| 13 | `GroundItem` |
| 14 | `GroundItemTag` |
| 15 | `ShopState` |
| 16 | `XpShareComponent` |
| 17 | *(unassigned)* |
| 18 | `CryBits.Client.Components.NetworkId` — registered outside Simulation, by the launcher (`src/CryBits.Client.Launcher/LauncherApp.cs:99`, `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:143`) |
| 19 | `MapLoadingTag` |
| 20 | `AttackHit` |
| 21 | `CollidableTag` |

`RegisterDefault()` is called by `CryBits.Server` (`src/CryBits.Server/Server.cs:49`) and by both launcher entry points (`src/CryBits.Client.Launcher/LauncherApp.cs:98`, `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:142`). The `CryBits.Client` library itself never calls it — it only registers intent tags (`src/CryBits.Client/Game.cs:118-145`) and relies on the launcher process having populated the component registry first. Tags are the wire vocabulary for component payloads inside `DeltaPacket`/`KeyframePacket` `ComponentData` entries (`src/CryBits.Host/Replication/DeltaEncoder.cs:39-46`).

### 7.3 Intent field reference and consumers

| Intent | Fields | Producer | Consumer |
|---|---|---|---|
| `MoveIntent` | `Direction Direction, Movement Movement` | client (`IntentPacket` tag 1); `WanderBehavior`; `PathFollowSystem` | `MovementSystem` (`Systems/Movement/MovementSystem.cs:16`) |
| `AttackIntent` | `EntityId? TargetId` | client (tag 2); `AggressiveBehavior` | `CombatSystem` (`Systems/Combat/CombatSystem.cs:26`) |
| `AddPointIntent` | `byte AttributeNum` | client (tag 3) | `LevelingSystem` (`Systems/Progression/LevelingSystem.cs:16`) |
| `CollectItemIntent` | — | client (tag 4) | `InventorySystem` (`Systems/Inventory/InventorySystem.cs:22`) |
| `DropItemIntent` | `byte SlotIndex, short Amount` | client (tag 5) | `InventorySystem` (`:25`) |
| `InventorySwapIntent` | `short SlotOld, short SlotNew` | client (tag 6) | `InventorySystem` (`:39`) |
| `InventoryUseIntent` | `int SlotIndex` | client (tag 7) | `InventorySystem` (`:32`) |
| `EquipmentRemoveIntent` | `byte Slot` | client (tag 8) | `EquipmentSystem` (`Systems/Inventory/EquipmentSystem.cs:16`) |
| `HotbarAddIntent` | `short HotbarSlot, SlotType Type, short Slot` | client (tag 9) | `HotbarSystem` (`Systems/Inventory/HotbarSystem.cs:17`) |
| `HotbarSwapIntent` | `short SlotOld, short SlotNew` | client (tag 10) | `HotbarSystem` (`:20`) |
| `HotbarUseIntent` | `short Slot` | client (tag 11) | `HotbarSystem` (`:23`) |
| `ChatMessageIntent` | `string Text, Message Type, string? Addressee` | client (tag 12) | `ChatSystem` (`Systems/Chat/ChatSystem.cs:16`) |
| `PartyInviteIntent` | `string PlayerName` | client (tag 13) | *(no system)* — Host `IntentIngress` → `PartyService.HandleInvite` (`src/CryBits.Host/Ingress/IntentIngress.cs:44-45`) |
| `PartyAcceptIntent` | — | client (tag 14) | `PartyService.HandleAccept` (`:46-47`) |
| `PartyDeclineIntent` | — | client (tag 15) | `PartyService.HandleDecline` (`:48-49`) |
| `PartyLeaveIntent` | — | client (tag 16) | `PartyService.HandleLeave` (`:50-51`) |
| `TradeInviteIntent` | `string PlayerName` | client (tag 17) | `TradeService.HandleInvite` (`IntentIngress.cs:32-33`) |
| `TradeAcceptIntent` | — | client (tag 18) | `TradeService.HandleAccept` (`:34-35`) |
| `TradeDeclineIntent` | — | client (tag 19) | `TradeService.HandleDecline` (`:36-37`) |
| `TradeLeaveIntent` | — | client (tag 20) | `TradeService.HandleLeave` (`:38-39`) |
| `TradeOfferIntent` | `short OfferSlot, short InventorySlot, short Amount` | client (tag 21) | `TradeService.HandleOffer` (`:40-41`) |
| `TradeOfferStateIntent` | `TradeStatus State` | client (tag 22) | `TradeService.HandleOfferState` (`:42-43`) |
| `ShopBuyIntent` | `short Slot` | client (tag 23) | `ShopSystem` (`Systems/Shops/ShopSystem.cs:19`) |
| `ShopSellIntent` | `byte InventorySlot, short Amount` | client (tag 24) | `ShopSystem` (`:20`) |
| `ShopCloseIntent` | — | client (tag 25) | `ShopSystem` (`:21`) |
| `TradeCommitIntent` | `EntityId PartnerId, TradeCommitItem[] SourceItems, TradeCommitItem[] PartnerItems` | Host `TradeService.CommitTrade` (`src/CryBits.Host/Services/Trade/TradeService.cs:141`) | `InventorySystem` (`:52`) |
| `XpShareIntent` | `List<EntityId> Recipients` | Host `PartyService` (`src/CryBits.Host/Services/Party/PartyService.cs:112`, `:121`, `:153`) | `LevelingSystem` (`Systems/Progression/LevelingSystem.cs:20`) |

`TradeCommitItem(Guid ItemId, short SlotNum, short Amount)` is a payload record, not an `Intent`.

**Transport.** Intent tags 1–25 are registered identically in `CryBits.Server` (`src/CryBits.Server/Program.cs:32-56`) and `CryBits.Client` (`src/CryBits.Client/Game.cs:120-144`) into `CryBits.Protocol.Serialization.IntentRegistry`. `XpShareIntent` and `TradeCommitIntent` have **no** tag: they are host-internal and are never serialized to a packet.

`IntentIngress` deserializes the packet, dispatches party/trade intents to host services, and otherwise calls `funnel.Submit(intent with { SourceEntityId = entityId })` (`src/CryBits.Host/Ingress/IntentIngress.cs:53`), overwriting whatever `SourceEntityId` the client supplied with the authenticated session's entity id. Intents created inside systems already carry the correct source.

`MoveIntent.Movement` accepts `Walking` and `Moving`; only `Stopped` and out-of-range values are rejected (`Systems/Movement/MovementSystem.cs:42`). There is no speed difference between the two accepted values.

### 7.4 Sim events: fields, producers, consumers

| Event | Fields | Raised by | Read by |
|---|---|---|---|
| `ChatMessageEvent` | `EntityId RecipientId, string Text, int ColorArgb` | `ChatSystem` (`:34`, `:48`, `:58`, `:60`, `:65`), `NpcBrainSystem` (`:138`), `CombatSystem` (`:68`), `InventorySystem` (`:223`, `:230`), `ShopSystem` (`:87`, `:94`, `:103`, `:122`, `:129`, `:137`) | Host `EventFanout` → `ChatSender.SendMessage(session, text, color)` (`src/CryBits.Host/Replication/EventFanout.cs:27-31`) |
| `CombatAttackEvent` | `EntityId AttackerId, EntityId? VictimId, Guid MapId, bool Hit` | `CombatSystem` (`:108`) | `AggroSystem` (only `Hit: true`, `Systems/Combat/AggroSystem.cs:13`) |
| `InventorySwappedEvent` | `EntityId EntityId, short SlotOld, short SlotNew` | `InventorySystem` (`:48`) | `HotbarSystem` (`:30`) |
| `ItemEquippedEvent` | `EntityId PlayerId, int EquipSlot, Guid? ItemId, Guid? OldItemId` | `EquipmentSystem` (`:53`, `:77`) | `InventorySystem` (only when `OldItemId.HasValue`, `:112`) |
| `ItemGivenEvent` | `EntityId EntityId, Guid ItemId, short Amount` | `ShopSystem` (`:102`, `:140`) | `InventorySystem` (`:105`) |
| `ItemTakenEvent` | `EntityId EntityId, byte SlotIndex, short Amount` | `EquipmentSystem` (`:27`), `ShopSystem` (`:101`, `:139`) | `InventorySystem` (`:98`) |
| `ItemUsedEvent` | `EntityId PlayerId, int SlotIndex, Guid ItemId, bool DirectUse` | `HotbarSystem` (`:65`, `DirectUse: true`), `InventorySystem` (`:237`, `DirectUse: false`) | `EquipmentSystem` (`:22`); `InventorySystem` (`:91`, only `DirectUse: true`) |
| `LootDroppedEvent` | `Guid MapId, int X, int Y, Guid ItemId, short Amount, long DespawnTick` | `InventorySystem` (`:120`, `:206`), `DeathSystem` (`:64`) | `GroundItemSystem` (`:15`) |
| `NpcAttackedEvent` | `EntityId AttackerId, EntityId NpcInstanceId` | `CombatSystem` (`:82`, shopkeeper only) | `ShopSystem` (`:37`, opens the shop) |
| `NpcDiedEvent` | `EntityId EntityId, Guid MapId, Guid NpcDefId, int NpcIndex, EntityId? SourceId` | `CombatSystem` (`:127`) | `LevelingSystem` (`:53`), `DeathSystem` (`:21`), `NpcRespawnSystem` (`:19`) |
| `PlayerDiedEvent` | `EntityId EntityId, EntityId? SourceId` | `CombatSystem` (`:122`), `InventorySystem` (`:263`) | `LevelingSystem` (`:34`), `DeathSystem` (`:19`) |
| `PlayerDisconnectedEvent` | `EntityId PlayerId` | Host `CharacterService.Leave` (`src/CryBits.Host/Services/CharacterService.cs:167`) | **none** — no reader anywhere in the repository |
| `PlayerStartedMovingEvent` | `EntityId PlayerId` | `MovementSystem` (`:54`, players only) | `ShopSystem` (`:27`, closes the shop) |
| `PlayerWarpedEvent` | `EntityId PlayerId, Guid OldMapId, Guid NewMapId, bool NeedsMapData` | `DeathSystem` (`:49`) | `ShopSystem` (`:32`, closes the shop); `EventFanout` (`:24`, sends map data + AOI chunks when `NeedsMapData`) |
| `XpAwardedEvent` | `EntityId EntityId, int Amount` | `InventorySystem` (`:242`, potion XP) | `LevelingSystem` (`:30`, applies to players only) |

No sim event is serialized. Only `ChatMessageEvent` and `PlayerWarpedEvent` leave the process, and they leave as `ChatPacket`/map-content packets produced by `EventFanout`, not as `SimEvent` payloads.

### 7.5 Formula arithmetic

| Formula | Exact expression | Source |
|---|---|---|
| `CombatFormulas.BaseDamage(strength, weaponDamage)` | `(short)(strength + weaponDamage)` | `Formulas/CombatFormulas.cs:9-10` |
| `CombatFormulas.BaseDefense(resistance)` | `resistance` (identity) | `:12` |
| `CombatFormulas.NetDamage(attackerDamage, victimDefense)` | `(short)Math.Max(0, attackerDamage - victimDefense)` | `:14-15` |
| `LevelingFormulas.ExperienceNeeded(level)` | `50 * level * (level + 1)` | `Formulas/LevelingFormulas.cs:13` |
| `LevelingFormulas.PartyXpWeight(d)` | `k = d<3 ? 1.15 : d<6 ? 1.55 : d<10 ? 1.85 : 2.3`; return `1 / Math.Pow(k, Math.Min(15, d))` | `:20-29` |
| `VitalFormulas.MaxVital(Hp, base, vit, int, lvl)` | `(short)(base + (vit * lvl * 9 / 8) + 1)` | `Formulas/VitalFormulas.cs:21` |
| `VitalFormulas.MaxVital(Mp, base, vit, int, lvl)` | `(short)(base + (int * lvl * 5 / 8) + 1)` | `:22` |
| `VitalFormulas.MaxVital(other, …)` | `1` | `:23` |
| `VitalFormulas.VitalRegeneration(Hp, max, vit, int)` | `(short)((max / 20) + (vit * 3 / 10))` | `:31` |
| `VitalFormulas.VitalRegeneration(Mp, max, vit, int)` | `(short)((max / 20) + (int / 10))` | `:32` |
| `VitalFormulas.VitalRegeneration(other, …)` | `1` | `:33` |

All arithmetic is integer arithmetic on `short`/`int` with a final narrowing cast; divisions truncate toward zero, and `(short)` casts can overflow silently. `ExperienceNeeded` returns `int` and is recomputed on every level-up iteration (`LevelingSystem.CheckLevelUp`, `:100-115`); `LevelComponent.ExpNeeded` exposes the same call as a property (`Components/LevelComponent.cs:9`).

Level-up loop (`Systems/Progression/LevelingSystem.cs:108-115`): while `newExp >= expNeeded`, `newLevel++`, `newPoints += Globals.Config.NumPoints`, `newExp -= expNeeded`, then `expNeeded = ExperienceNeeded(newLevel)`.

Party split (`:120-153`): for each live recipient compute `PartyXpWeight(|killerLevel - memberLevel|)`; if the weight sum exceeds 1, normalise each weight by dividing by that sum; grant `(int)(value / 2 * weight)` to each member; the killer receives `value - sum(granted)`.

### 7.6 Spawner composition (exact `Set` sequences)

**NPC — `NpcSpawner.Spawn(world, mapId, npcIndex)`** (`src/CryBits.Simulation/Spawners/NpcSpawner.cs:13-41`). Returns `default` (`EntityId(0)`) if the map or NPC definition is missing.

| # | `Set` call | Value source |
|---|---|---|
| — | `world.Entities.Create()` (`:22`) | bypasses `World.Create`; same effect |
| 1 | `NpcState(Index: npcIndex, NpcDefId: npcSpawn.NpcId)` | `MapNpc` at `Map.Npc[npcIndex]` |
| 2 | `Position(mapId, x, y, Direction.Down)` | fixed `MapNpc.X/Y` when `MapNpc.Spawn` is true; otherwise a random unblocked tile |
| 3 | `Vitals(Hp: npc.Vital[0], Mp: npc.Vital[1], MaxHp: npc.Vital[0], MaxMp: npc.Vital[1])` | `Npc.Vital` — current equals max |
| 4 | `LevelComponent(Level: 1)` | **constant**, not from the definition |
| 5 | `AttributesComponent((short[])npc.Attribute.Clone())` | `Npc.Attribute` |
| 6 | `AttackCooldown()` | `NextAllowedTick = 0`, so an NPC may attack on tick 0 |
| 7 | `NpcTag()` | — |
| 8 | `CollidableTag()` | — |

Spawn position selection: when `MapNpc.Spawn` is set, `(X, Y)` is used verbatim with no blocking check; otherwise every tile of every chunk with non-null `Tiles` is enumerated, unblocked tiles are collected into a list, and one is chosen with `Random.Shared.Next` (`:43-66`). If no chunk has tiles, the position falls back to `(0,0)` (`:49`, `:64`).

No `PlayerAppearance`, `PathFollow`, `Vitals` clamping, `LevelComponent.Experience`, or `InventoryState` is created.

**Player from saved data — `PlayerSpawner.Spawn(world, data)`** (`src/CryBits.Simulation/Spawners/PlayerSpawner.cs:16-73`). Throws `ArgumentNullException` if the class is missing from the catalog (`:19`).

| # | `Set` call | Value source |
|---|---|---|
| — | `world.Entities.Create()` (`:28`) | |
| 1 | `Position(data.MapId, data.X, data.Y, (Direction)data.Direction)` | `Character` |
| 2 | `PlayerAppearance(data.Name, data.ClassId, class.TextureMale/Female[min(data.TextureNum, Count-1)], data.Gender)` | `Character` + `Class.Texture*` |
| 3 | `LevelComponent(data.Level, data.Experience, data.Points)` | `Character` |
| 4 | `AttributesComponent((short[])data.Attributes.Clone())` | `Character.Attributes` |
| 5 | `Vitals(hp, mp, maxHp, maxMp)` where `hp = data.Hp > 0 ? data.Hp : maxHp` (same for mp) | `Character` + `VitalFormulas.MaxVital` |
| 6 | `InventoryState(ItemSlot[30])` | `Character.InventoryIds/InventoryAmounts`, padded with `(Guid.Empty, 0)` |
| 7 | `EquipmentState(Guid[5])` | `Character.Equipment`, padded with `Guid.Empty` |
| 8 | `HotbarState(HotbarSlot[10])` | `Character.HotbarTypes/HotbarSlots`, padded with `(SlotType.None, 0)` |
| 9 | `AttackCooldown()` | `NextAllowedTick = 0` |
| 10 | `PlayerTag()` | — |
| 11 | `CollidableTag()` | — |

`maxHp`/`maxMp` come from `VitalFormulas.MaxVital` using `Class.Vital[0 or 1]`, `Class.Attribute[Vitality]`, `Class.Attribute[Intelligence]`, and `data.Level` (`:21-26`). Texture index uses `Math.Min(data.TextureNum, Count - 1)`, i.e. clamped at the top only, and negative values would index out of range.

**Player from class — `PlayerSpawner.Spawn(world, name, class, gender, textureNum)`** (`:75-120`). Same 11 `Set` calls, but: `LevelComponent(Level: 1)` with default experience/points; `AttributesComponent` cloned from `Class.Attribute`; full HP/MP; empty inventory/equipment/hotbar; spawn position and direction from `Class.SpawnMapId/SpawnX/SpawnY/SpawnDirection`; texture index is `Class.TextureMale/Female[textureNum]` with **no clamp** (`:94`).

**Ground item — `GroundItemSpawner.Spawn(...)`** (`src/CryBits.Simulation/Spawners/GroundItemSpawner.cs:9-22`). Returns `null` when the map id is not in `world.MapDefs`.

| # | `Set` call | Value |
|---|---|---|
| — | `world.Entities.Create()` (`:15`) | |
| 1 | `Position(mapId, x, y, Direction.Down)` | arguments |
| 2 | `GroundItem(itemDefId, amount, despawnTick)` | arguments |
| 3 | `GroundItemTag()` | — |

No `CollidableTag`; ground items therefore never block movement, but `ChunkGrid.FindAt<GroundItem>` finds them for pickup.

The return type differs across spawners (nullable `EntityId?`, `EntityId`, or `default(EntityId)`), so callers must check three different ways.

## 8. Contracts & Boundaries

### 8.1 Public surface

| Type | Visibility | Contract |
|---|---|---|
| `World` | public sealed | The entire simulation API: entity CRUD, catalog/map access, spatial grid, events, dirty tracking, tick counter. |
| `EntityRegistry` | public sealed | Exposed as `World.Entities`; all component/version query methods are public, including `GetVersion`/`GetRemovalVersion`/`GetRemovals`, which only replication uses. |
| `WorldEvents`, `ComponentObserver<T>`, `ComponentAdded/Changed/Removed<T>` | public | Client view models subscribe through `world.Events.On<T>()`. |
| `ComponentAction`, `IComponentSubscription`, `ComponentSubscription<T>` | internal | `internal enum` at `Core/WorldEvents.cs:5`; the subscription interface/class are `internal`. |
| `Tick`, `TickPipeline`, `CommandBuffer`, `DirtyTracking`, `EntityId`, `SpawnBuilder` | public | Pipeline/command APIs used by Host and Client. |
| `ISimulationSystem` | public | The only extension point for tick stages. |
| `ChunkGrid`, `Pathfinder` | public static/sealed | Pathfinder and tile-blocking helpers are used by behaviors and by Host chunk payload construction. |
| `NpcSpawner`, `PlayerSpawner`, `GroundItemSpawner` | public static | Called by Host services, respawn system, and (different implementations) client spawners. |
| `CombatFormulas`, `LevelingFormulas`, `VitalFormulas`, `SimulationConstants`, `ComponentTypes` | public static | |
| All component and event records, all intent records | public | |

There is no `InternalsVisibleTo` in `CryBits.Simulation`; the only ones in the solution are on `CryBits.Host` for `CryBits.Server` and `CryBits.Client.Launcher` (`src/CryBits.Host/CryBits.Host.csproj:19-20`).

### 8.2 Boundaries that leak

- **Simulation → Protocol.** `ComponentTypes.cs` is the only file in Simulation that references Protocol, and it does so purely to populate Protocol's static tag dictionary. The registry is process-global (`static readonly Dictionary`), so tag registration is a startup-order dependency, not a scoped service.
- **Simulation → Definitions.** Every component that carries definition identity (`NpcState.NpcDefId`, `GroundItem.ItemDefId`, `PlayerAppearance.ClassId`) is a `Guid`; the actual definition objects are reached through `World.Catalog` at use time. `World.MapDefs` duplicates `Catalog.Maps` as a mutable per-world dictionary.
- **`World` owns a `Dictionary<Guid, Map>` and a `ChunkGrid` by reference.** `Map.Chunks` is the same object the editor/loader produced (`[JsonIgnore] public Dictionary<ChunkCoord, MapChunk> Chunks`), so simulation code reads live definition state.
- **Component events are a public extension surface.** Client view models hold subscriptions on a `World` they do not own; the `World` outlives individual subscriptions and never tracks them.
- **`EntityRegistry` is reachable and writable from outside `World`.** Spawners call `world.Entities.Create()`, Host services call `world.Entities.Get<PlayerAppearance>(...)` directly, and `EntityRegistry.Set` performs its own liveness check independently of `World.Set` — but bypasses `Dirty.Mark` and `Events.Raise`.

### 8.3 Events in / out of the subsystem

| Direction | Mechanism |
|---|---|
| In | `Tick.Intents` filled by `IntentFunnel` (network) and by systems (`NpcBrainSystem`, `PathFollowSystem`) |
| In | Direct `World` mutation from Host network handlers during `Transport.Poll` (`CharacterService.Join/Leave`, `ContentService`) |
| Out | `Tick.Events` → `EventFanout` (chat, map data) |
| Out | `World.Dirty` → `DeltaReplicator` → `DeltaEncoder` |
| Out | `EntityRegistry` versions → `DeltaEncoder` incremental filtering |
| Out | `WorldEvents` → client UI view models; `WorldEvents` → `ChunkGrid` (internal) |
| Out | `ChunkGrid` queries → `InterestManager`, `NpcBrainSystem`, `ChunkPayloadBuilder`, `World.FindPlayer` |

## 9. Configuration & Tunables

| Setting | Location | Value | Effect |
|---|---|---|---|
| `SimulationConstants.TicksPerSecond` | `SimulationConstants.cs:5` | `20` | Drives `TickDriver`'s 50 ms timer and all tick/second conversions |
| `SimulationConstants.AttackSpeedTicks` | `:6` | `15` | Minimum ticks between attacks: `tick < cooldown.NextAllowedTick + 15` rejects (`CombatSystem.cs:40`) |
| `SimulationConstants.RegenIntervalTicks` | `:7` | `100` | `VitalsRegenSystem` gate |
| `SimulationConstants.GroundItemDespawnTicks` | `:8` | `20 * 300` = 6000 | Ground-item lifetime added to the current tick |
| `ChunkGrid.ChunkSize` | `Spatial/ChunkGrid.cs:12` | `32` | Chunk bucket size and map chunk size; must match `MapChunk.Tiles` dimensions |
| `ChunkGrid.GetNeighborhood` default radius | `:53` | `2` chunks | 5×5 chunk window (160×160 tiles) |
| `InterestManager.AoiRadius` | `src/CryBits.Host/Replication/InterestManager.cs:12` | `2` | Declared but the call to `GetNeighborhood(center)` relies on the default, not this constant |
| `Pathfinder.FindPath` `maxRange` | `Spatial/Pathfinder.cs:9` | `20` | Sets the step budget to `maxRange² = 400`; `FleeBehavior` passes `12` (144) |
| `EntityRegistry._nextId` initial | `Core/EntityRegistry.cs:10` | `1` | First allocated id is 1; `0` is never allocated and is used as a failure sentinel by spawners |
| `Globals.MaxInventory` | `src/CryBits.Definitions/Globals.cs:12` | `30` | Array length for `InventoryState`; also the persistence array length |
| `Globals.MaxHotbar` | `:14` | `10` | Array length for `HotbarState` |
| `Globals.Config.NumPoints` | `src/CryBits.Definitions/Globals.cs:6` → `ServerConfig.cs:15` | `3`, loaded from `settings.json` | Attribute points granted per level (`LevelingSystem.cs:111`) |
| NPC brain cadence | `Systems/Npc/NpcBrainSystem.cs:23` | `TicksPerSecond / 2` = 10 ticks (500 ms) | Brain + path advance rate |
| NPC say / wander probabilities | `NpcBrainSystem.cs:14`, `WanderBehavior.cs:11`, `IdleBehavior.cs:14` | `Random.Shared.Next(0,3) != 0` → 1-in-3 | Per-brain-tick chance |
| Attack tolerance window (client-visible) | `Globals.AttackSpeed` | `750` ms | Mirrors `AttackSpeedTicks`; read only by client combat systems (`src/CryBits.Client/Systems/Combat/AttackSystem.cs:40`), never by Simulation |

All of these are compile-time constants except `Globals.Config`; none are read from a config file by the Simulation project itself.

## 10. Extension Points

### Add a component

1. Create `Components/X.cs` as `[MemoryPackable] public sealed partial record X(...)`. Use only value-typed fields or accept the reference-equality consequence for collections (§5.1).
2. Register a tag in `ComponentTypes.RegisterDefault()`. Ids 1–16 and 19–21 are used by Simulation, 18 is taken by the launcher for `NetworkId`, and 17 is unassigned; the next free tags are 17 and 22. Update the mirror table in §7.2.
3. If the component must replicate, no further work is needed — `DeltaEncoder` iterates `GetAllComponents` and filters by `ComponentTypeRegistry.Tag(type)`.
4. If the component needs a spatial or side-effect reaction, add a subscription in `World.SetupSpatialGrid` or a system-level subscription.
5. Client-side, `SnapshotApplier.ApplyComponents` deserializes any registered tag through `MemoryPackSerializer.Deserialize(type, data)` with no per-type code, so new replicable components require no client change unless a renderer must read them.

### Add an intent

1. Define the record in `Intents/*.cs` as `[MemoryPackable] public sealed partial record XIntent(EntityId SourceEntityId, ...) : Intent(SourceEntityId)`.
2. If the client may send it, register a tag in **both** `src/CryBits.Server/Program.cs` and `src/CryBits.Client/Game.cs` and add a sender call on the client.
3. If it must be routed to a host service instead of the tick, add a branch in `IntentIngress.Handle` before the fallback `funnel.Submit`.
4. Otherwise add a `case`/`is` in the consuming system's `foreach (var intent in tick.Intents.All)` loop; verify the consuming system runs after any producer in the pipeline order table (§6.2).

### Add a sim event

1. Define `Events/XEvent.cs` as `public sealed record XEvent(long TickNumber, ...) : SimEvent(TickNumber)` — no MemoryPack attribute.
2. `tick.Events.Emit(new XEvent(tick.TickNumber, ...))` from a producer.
3. Read it in a later stage via `foreach (var ev in tick.Events.Events)` — but see §11 regarding appending during iteration. `DeathSystem` shows the index-based pattern that is safe under appends.
4. If it must reach clients, extend `EventFanout.Fanout` (the only place sim events become packets).

### Add a tick system

1. Implement `ISimulationSystem.Execute(World, Tick)` in `Systems/<Area>/`.
2. Insert it in `HostPipelineBuilder.Build` at the required position — position is the only ordering mechanism; there are no dependencies or priorities.
3. If it mutates components while iterating `world.Entities.All`, either collect targets first or use `CommandBuffer` (the established pattern in `VitalsRegenSystem`, `PathFollowSystem`, `GroundItemSystem`).
4. If it uses per-system timing, add a `private long _lastTick` gate as the three existing interval systems do.

### Add an NPC behavior

`INpcBehavior.GetNextAction(World, EntityId, Npc) → Intent?` (`Systems/Npc/INpcBehavior.cs:8`). Implementations are selected in `NpcBrainSystem.PickBehavior` (`:52-62`) from `Npc.Movement`/`Npc.Behaviour` and current vitals; a new behavior must be added to that switch (there is no registry or attribute-based discovery).

### Add a formula

Add a static method to the relevant `Formulas/*` class. Formulas take primitives, not `World`, and return primitives; they are the only place arithmetic constants live outside `SimulationConstants`.

## 11. Cross-Cutting Observations

- **`World.Set` marks dirty unconditionally** (`Core/World.Entity.cs:50`) while raising `Changed` only on inequality (`:54`). Dirty tracking and component events therefore have different notions of "changed".
- **Collection-bearing components compare by reference.** `AttributesComponent`, `InventoryState`, `EquipmentState`, `HotbarState`, `XpShareComponent`, and `PathFollow` wrap mutable collections, so `Set` with a fresh array raises `Changed` even for identical contents, and `Set` with a shared mutated array raises nothing. No system mutates a retrieved component's collection in place: every write clones first (`InventorySystem.cs:148`, `:169`, `LevelingSystem.cs:72`, `EquipmentSystem.cs:40`, `:67`, `HotbarSystem.cs:41`) or uses `with` (`PathFollowSystem.cs:33`). `PathFollowSystem` reuses the same `Steps` list across `Set` calls; `NextIndex` is what changes.
- **Component scalar fields cannot be mutated in place** — positional records generate `init` accessors — so the "fetch and mutate" aliasing hazard is confined to collection payloads and to code that keeps a reference to a component it previously stored.
- **`World.Set<T>` ignores `T`.** The runtime type is the storage key (`Core/World.Entity.cs:34`, `:47`), while `Get<T>`/`Has<T>`/`Remove<T>` key on `typeof(T)`. This is safe only because every component type is sealed.
- **Two independent `EntityId` failure sentinels.** `NpcSpawner.Spawn` returns `default` (`EntityId(0)`), `GroundItemSpawner.Spawn` returns `null`, and `PlayerSpawner` throws on a missing class. `EntityId(0)` is never allocated (ids start at 1), but `IsAlive(default)` is the only way to detect the NPC case.
- **`AttackCooldown` is semantically a timestamp, not a countdown.** It is set to `tick.TickNumber` (`CombatSystem.cs:99`) and read as `NextAllowedTick + AttackSpeedTicks` (`:40`). Spawners initialise it to `0`, which permits an immediate attack.
- **Entity destruction records removal version `0`, not the current tick** (`Core/EntityRegistry.cs:32`), so per-component removals for destroyed entities never satisfy `removalVersion > LastAckedTick`. Entity removal is communicated through `RemovedEntities` (`DeltaEncoder.cs:62-67`). The `_removalVersions` entries for destroyed entities are never cleaned up.
- **`EntityRegistry.Clear()` does not reset `_nextId`** (`:36-42`), so ids keep increasing after a world reset. `World.Clear()` also leaves `TickCount` untouched.
- **`World.Destroy` raises `Removed` before removing the entity from `_aliveEntities`**, so `world.IsAlive(id)` is still true inside every removal callback, and tag filters on *any* component match during destruction. The inverse holds for `Remove<T>`, which deletes before raising.
- **`WorldEvents.Raise` iterates the live subscription list** (`Core/WorldEvents.cs:49`) — subscribing or disposing inside a handler invalidates the enumeration, and handler exceptions propagate into the writing system.
- **Two event-buffer iteration styles coexist.** `DeathSystem` iterates with an index against a captured `count` (`Systems/Combat/DeathSystem.cs:15-23`), which tolerates appends; `EquipmentSystem` (`:20-28`) and `InventorySystem` (`:88-125`) use `foreach` over `IReadOnlyList<SimEvent>` and emit into the same buffer inside the loop (`EquipmentSystem.cs:27`, `InventorySystem.cs:120`), which would invalidate the enumerator if those branches execute.
- **Same-tick vs next-tick consumption is an emergent property of stage order, not an explicit contract.** `ShopSystem` (13) emits `ItemTakenEvent`/`ItemGivenEvent` consumed by `InventorySystem` (10), and `HotbarSystem` (12) emits `ItemUsedEvent` consumed by `EquipmentSystem` (9) and `InventorySystem` (10): all three are applied one tick late. `XpAwardedEvent` from `InventorySystem` (10) is likewise consumed by `LevelingSystem` (7) one tick later. See §6.4.
- **`PathFollowSystem` (3) runs before `MovementSystem` (4)** and enqueues a `MoveIntent` per entity per 10-tick interval, so the intent is consumed in the same tick it is produced; `NpcBrainSystem` (2) likewise produces `MoveIntent`/`AttackIntent` that are consumed at stages 4 and 5.
- **`PathFollow` is the only component with no wire tag and no `[MemoryPackable]`** (`Components/PathFollow.cs:5`), and the only component without a `Components/*` companion registration in `ComponentTypes`. It exists only on the authoritative side.
- **`HotbarSlot` lacks `[MemoryPackable]`** while `ItemSlot` has it (`src/CryBits.Definitions/Slots/HotbarSlot.cs:5` vs `ItemSlot.cs:5`), even though `HotbarState` (tag 10) serializes `HotbarSlot[]`. `Simulation` itself never serializes `HotbarState`; the Host/Client do through MemoryPack.
- **`PlayerDisconnectedEvent` has no consumer.** It is emitted at `src/CryBits.Host/Services/CharacterService.cs:167` into `host.CurrentTick?.Events` and read nowhere; if `Leave` is called outside a tick, `CurrentTick` is `null` and the event is discarded.
- **`ChunkGrid.Add` does not relocate an entity that already has a chunk entry** (`:19-26`); only `Move` does. All current placement flows go through `Position` `Added` (first time) and `Changed` (subsequent), so the two paths are distinct in practice.
- **The spatial grid is a single global index across all maps**; every consumer must re-filter by `Position.MapId` (`ChunkGrid.FindAt:107`, `NpcBrainSystem:126`, `InterestManager` implicitly via one-map keyframes).
- **`InterestManager` caches `world.SpatialGrid` by reference** (`src/CryBits.Host/Replication/InterestManager.cs:10`), while `World.Clear()` replaces the grid instance (`Core/World.cs:60`) — the two diverge after a clear.
- **`NpcBrainSystem` and `PathFollowSystem` share the exact same 10-tick gate** but keep independent `_lastTick` fields, so their phase can diverge if a tick is skipped.
- **`CombatSystem` removes `AttackHit` from every entity at the start of each execution** (`:22-23`), making it a one-tick component; the client reads it in `AttackHitSystem` (`src/CryBits.Client/Systems/Combat/AttackHitSystem.cs:17`) and removes it after use (`:44`).
- **`World.FindPlayer` is a linear scan over all entities** (`Core/World.cs:36-47`) and is called per private-chat intent and by host services.
- **`NpcSpawner`'s random placement enumerates every tile of every chunk** on each spawn (`Spawners/NpcSpawner.cs:54-62`); `NpcRespawnSystem` calls it again on every respawn.
- **`Pathfinder` ignores `CollidableTag` entities** while `MovementSystem` refuses to enter their tiles (`Spatial/Pathfinder.cs:48` vs `Systems/Movement/MovementSystem.cs:48`), so a produced path can be partially unwalkable.
- **`World.MapDefs` is a second index over `Catalog.Maps`**, populated by `WorldInitializer` (`src/CryBits.Host/Core/WorldInitializer.cs:10-16`) and consulted by spawners, `ChunkGrid.IsTileBlocked`, `CombatSystem` (`:35`), and `NpcRespawnSystem` (`:34`). Definition lookups themselves always go through `Catalog` (`world.Catalog.Npcs`, `.Items`, `.Classes`, `.Shops`).
- **All `Tick` buffers are allocated per tick** (`src/CryBits.Host/Core/WorldHost.cs:48`) — no pooling. Two `List<T>` plus two objects per tick at 20 Hz.

## 12. Open Questions

| Question | File that would answer it |
|---|---|
| Is `GetRemovalVersion` (singular) intentionally retained for future use, or dead? | `src/CryBits.Simulation/Core/EntityRegistry.cs:126` — no call sites exist |
| Was component tag 17 ever assigned, and is 18 reserved permanently for `NetworkId`? | `src/CryBits.Simulation/ComponentTypes.cs:25-26`; the only 18 registration is `src/CryBits.Client.Launcher/LauncherApp.cs:99` |
| Does MemoryPack serialize `HotbarSlot[]` correctly without `[MemoryPackable]` on `HotbarSlot`? | `src/CryBits.Definitions/Slots/HotbarSlot.cs:5`, `src/CryBits.Simulation/Components/HotbarState.cs:7` |
| Is the append-during-`foreach` in `EquipmentSystem`/`InventorySystem` actually reachable in production, or prevented by upstream guards? | `src/CryBits.Simulation/Systems/Inventory/EquipmentSystem.cs:19-28`, `src/CryBits.Simulation/Systems/Inventory/InventorySystem.cs:87-125` |
| Should `PlayerDisconnectedEvent` have a consumer (e.g. session cleanup or broadcast)? | `src/CryBits.Simulation/Events/PlayerDisconnectedEvent.cs:5`; no reader in `src/` |
| Is `AttackCooldown` meant to store the last-attack tick or the next-allowed tick? The field name and both read sites disagree. | `src/CryBits.Simulation/Components/AttackCooldown.cs:6` vs `Systems/Combat/CombatSystem.cs:40` and `:99` |
| Is there an intended difference between `Movement.Walking` and `Movement.Moving`? `MovementSystem` validates but does not branch. | `src/CryBits.Simulation/Systems/Movement/MovementSystem.cs:42` |
| Does anything ever reset `World.TickCount`, and what happens to version comparisons if it did? | `src/CryBits.Simulation/Core/World.cs:13`; only `WorldHost.Tick` mutates it |
| Why do `Spawners/NpcSpawner` and `Spawners/GroundItemSpawner` use `world.Entities.Create()` rather than `world.Create()`? | `src/CryBits.Simulation/Spawners/NpcSpawner.cs:22`, `GroundItemSpawner.cs:15` |
| Is `MapNpc.Zone` used anywhere in simulation (it is read by no code in scope)? | `src/CryBits.Definitions/Maps/MapNpc.cs:9` |
| `InterestManager.AoiRadius` is declared but unused; is a per-observer radius intended? | `src/CryBits.Host/Replication/InterestManager.cs:12`, `:20` |
