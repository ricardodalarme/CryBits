# Definitions & Content Model

## 1. Purpose & Scope

`CryBits.Definitions` is the engine's shared content vocabulary: the `Definition` base type, the `DefinitionCatalog` container, global constants, server configuration defaults, and every authored content record (class, item, NPC, shop, map, chunk, tile) plus the enums that describe them. It is a pure data assembly — 42 source files, 614 lines, no executable subsystem logic beyond constructors, two computed properties, and two lookup helpers.

It is **not** responsible for: loading or saving content (that is `CryBits.Persistence`), validating content, allocating entity ids, turning definitions into simulated entities (`CryBits.Simulation`'s spawners), or defining the wire envelope (that is `CryBits.Protocol`). Those consumers are documented in their own files; this document covers only what the types *are* and what their attributes imply.

## 2. Position in the Architecture

`CryBits.Definitions` is the bottom of the dependency graph. Its only package reference is `MemoryPack` (`src/CryBits.Definitions/CryBits.Definitions.csproj:13-15`); it has **zero project references** and does not reference SFML, Avalonia, LiteNetLib, or any other engine project.

| Relationship | Project | Evidence |
|---|---|---|
| Referenced by | `CryBits.Protocol` | `src/CryBits.Protocol/CryBits.Protocol.csproj:17-19` |
| Referenced by | `CryBits.Persistence` | `src/CryBits.Persistence/CryBits.Persistence.csproj:20` |
| Referenced by | `CryBits.Simulation` | `src/CryBits.Simulation/CryBits.Simulation.csproj:18` |
| Referenced by | `CryBits.Host` | `src/CryBits.Host/CryBits.Host.csproj:24` |
| Referenced by | `CryBits.Server` | `src/CryBits.Server/CryBits.Server.csproj:27` |
| Referenced by | `CryBits.Client.Framework`, `CryBits.Client`, `CryBits.Client.Launcher` | `src/CryBits.Client.Framework/CryBits.Client.Framework.csproj:20`, `src/CryBits.Client/CryBits.Client.csproj:28`, `src/CryBits.Client.Launcher/CryBits.Client.Launcher.csproj:30` |
| Referenced by | `CryBits.Editors` | `src/CryBits.Editors/CryBits.Editors.csproj:46` |

The assembly therefore loads in **every** process: dedicated server, game client, editor shell, launcher, and the embedded offline host. No `InternalsVisibleTo` exists, so the whole surface is public.

`ServerConfig` is declared in namespace `CryBits` (`src/CryBits.Definitions/ServerConfig.cs:3`) while `Globals` is in `CryBits.Definitions` (`src/CryBits.Definitions/Globals.cs:3`) — two namespaces for one assembly, and consumers reach `Config` through `using static CryBits.Definitions.Globals;` (e.g. `src/CryBits.Client.Framework/Network/Connection.cs:6,42`).

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
|---|---|---|
| Definition | Base record giving content a `Guid Id` and a `string Name`; every authored class/item/NPC/shop/map derives from it. | `src/CryBits.Definitions/Common/Definition.cs:5-27` |
| Catalog | In-memory `Dictionary<Guid, T>` per content kind, injected app-wide as a singleton. | `src/CryBits.Definitions/Catalog/DefinitionCatalog.cs:9-16` |
| Id | `Guid` generated in the `Definition` constructor; the only stable identifier content has. | `src/CryBits.Definitions/Common/Definition.cs:14` |
| Chunk | Fixed-size square block of tiles addressed by `ChunkCoord` and versioned with a `long Version`. | `src/CryBits.Definitions/Maps/MapChunk.cs:6-20`, `src/CryBits.Definitions/Maps/ChunkCoord.cs:6` |
| Chunk version | Monotonic `long` bumped by `WithNextVersion()`; `-1` is the eviction sentinel used on the wire. | `src/CryBits.Definitions/Maps/MapChunk.cs:19`; sentinel at `src/CryBits.Host/Replication/DeltaReplicator.cs:97` |
| Zone | `byte` index (0..19) stored on `MapNpc` and `SpawnTile`; bounds imposed only by editor UI (`Globals.MaxZones`). | `src/CryBits.Definitions/Maps/MapNpc.cs:9`, `src/CryBits.Definitions/Maps/TileAttribute.cs:27`, `src/CryBits.Definitions/Globals.cs:44` |
| Tile attribute | Discriminated `TileAttributeUnion` subtype attached to a `TileData` (`NoAttribute`, `BlockedTile`, `WarpTile`, `SpawnTile`, `ItemTile`). | `src/CryBits.Definitions/Maps/TileAttribute.cs:5-33` |
| Texture index | `short`/`byte` index into a runtime-loaded texture list, not a file path or asset id. | `Item.Texture` (`src/CryBits.Definitions/Items/Item.cs:13`), `Npc.Texture` (`.../Npcs/Npc.cs:12`), `TileData.Texture` (`.../Maps/TileData.cs:7`) |
| Slot | Fixed-size storage position: inventory (`MaxInventory` = 30), equipment (`Equipment.Count` = 5), hotbar (`MaxHotbar` = 10). | `src/CryBits.Definitions/Globals.cs:12-14`, `src/CryBits.Definitions/Items/Equipment.cs:3-11` |
| Template async instance | `Definition` records are templates; `Character` is the persisted per-player instance; simulation components are the live instances. There is no shared base type between them. | `src/CryBits.Definitions/Characters/Character.cs:3-25` vs `src/CryBits.Definitions/Common/Definition.cs:5` |
| Currency | A shop's medium of exchange is itself an `Item` id (`Shop.CurrencyId`), not a numeric balance. | `src/CryBits.Definitions/Shops/Shop.cs:9` |

## 4. Directory & File Map

All paths are relative to `src/CryBits.Definitions/`. Line counts are physical lines.

### Catalog

| File | Lines | Responsibility |
|---|---|---|
| `Catalog/DefinitionCatalog.cs` | 16 | Holds five mutable id-keyed dictionaries of content. |

### Common

| File | Lines | Responsibility |
|---|---|---|
| `Common/Definition.cs` | 27 | MemoryPackable base record: `Guid Id`, `string Name`, id-based equality, `ToString() => Name`. |
| `Common/Access.cs` | 8 | Account access levels `None`/`Editor`/`Administrator`. |
| `Common/Direction.cs` | 10 | Facing `Up`/`Down`/`Left`/`Right` plus `Count`. |
| `Common/Message.cs` | 9 | Chat scopes `Local`/`Map`/`Global`/`Private`. |
| `Common/Movement.cs` | 8 | Movement state `Stopped`/`Walking`/`Moving`. |
| `Common/TextAlign.cs` | 8 | Text alignment `Left`/`Center`/`Right`. |
| `Common/TradeStatus.cs` | 9 | Trade phase `Waiting`/`Confirmed`/`Accepted`/`Declined`. |

### Characters

| File | Lines | Responsibility |
|---|---|---|
| `Characters/Character.cs` | 25 | Persisted player character instance (JSON, not MemoryPack, not a `Definition`). |
| `Characters/Attribute.cs` | 11 | Attribute indices `Strength`/`Resistance`/`Intelligence`/`Agility`/`Vitality` + `Count`. |
| `Characters/Gender.cs` | 7 | `Male`/`Female`, the only `: byte` enum in the assembly. |
| `Characters/Vital.cs` | 8 | Vital indices `Hp`/`Mp` + `Count`. |

### Classes / Items / Npcs / Shops / Slots

| File | Lines | Responsibility |
|---|---|---|
| `Classes/Class.cs` | 28 | Playable class: textures, spawn point, starting vitals/attributes, starting items. |
| `Items/Item.cs` | 33 | Item definition: stack/bind/rarity, requirements, potion effects, equipment stats. |
| `Items/BindOn.cs` | 9 | Bind trigger `None`/`Pickup`/`Equip` + `Count`. |
| `Items/Equipment.cs` | 11 | Equipment slot indices `Weapon`/`Armor`/`Helmet`/`Shield`/`Amulet` + `Count`. |
| `Items/ItemType.cs` | 8 | `None`/`Equipment`/`Potion`. |
| `Items/Rarity.cs` | 11 | `Common`..`Legendary` + `Count`. |
| `Items/SlotType.cs` | 7 | Hotbar slot content kind `None`/`Item`. |
| `Npcs/Npc.cs` | 33 | NPC definition: dialogue, texture, behaviour, vitals, drops, allies, movement, shop link. |
| `Npcs/NpcDrop.cs` | 11 | Drop entry `(ItemId, Amount, Chance)`. |
| `Npcs/Behaviour.cs` | 9 | `Friendly`/`AttackOnSight`/`AttackWhenAttacked`/`ShopKeeper`. |
| `Npcs/MovementStyle.cs` | 8 | `MoveRandomly`/`TurnRandomly`/`StandStill`. |
| `Shops/Shop.cs` | 20 | Shop definition: currency item, bought list, sold list, `FindBought`. |
| `Shops/ShopItem.cs` | 13 | Shop stock entry `(ItemId, Amount, Price)` with `ToString`. |
| `Slots/ItemSlot.cs` | 6 | `(Guid ItemId, short Amount)` MemoryPackable struct, used by `Class.Item`. |
| `Slots/HotbarSlot.cs` | 5 | `(SlotType Type, short Slot)` plain struct; **not** MemoryPackable. |
| `Slots/TradeSlot.cs` | 7 | `{short SlotNum, short Amount}` plain struct; **not** MemoryPackable. |

### Maps

| File | Lines | Responsibility |
|---|---|---|
| `Maps/Map.cs` | 27 | Map definition: moral, panorama, music, tint, default weather/fog/lighting, chunks, NPC spawns. |
| `Maps/MapChunk.cs` | 20 | Versioned tile block with per-chunk weather/fog/lighting overrides; `WithNextVersion()`. |
| `Maps/MapNpc.cs` | 13 | NPC placement on a map (id, zone, fixed-position flag, X, Y). |
| `Maps/ChunkCoord.cs` | 12 | `readonly record struct (short X, short Y)` with implicit tuple conversion and `"x,y"` `ToString`. |
| `Maps/TileData.cs` | 18 | One tile: texture, source cell, autotile flag, attribute union, layer; computed `IsBlocked`/`IsVisible`. |
| `Maps/TileAttribute.cs` | 41 | `TileAttributeUnion` hierarchy (5 MemoryPack unions) **and** the legacy `TileAttribute` enum. |
| `Maps/FogConfig.cs` | 10 | `(Texture, SpeedX, SpeedY, Alpha)` fog animation parameters. |
| `Maps/Layer.cs` | 7 | Tile layer `Ground`/`Fringe`. |
| `Maps/Moral.cs` | 7 | `Pacific`/`Dangerous` (PvP gating). |
| `Maps/WeatherType.cs` | 9 | `None`/`Rain`/`Thunder`/`Snow`. |

### Root, Helpers, Utils

| File | Lines | Responsibility |
|---|---|---|
| `Globals.cs` | 45 | Static `Config` instance plus grid/slot/speed/screen/weather/zone constants. |
| `ServerConfig.cs` | 20 | Mutable server settings record with hard-coded defaults (port 7001, 15 players, …). |
| `Helpers/Extensions/DictionaryExtensions.cs` | 10 | `Get(key)` extension returning `GetValueOrDefault`. |
| `Utils/ChatColors.cs` | 10 | Three ARGB `int` constants (White/Red/Green) built by `Rgb()`. |

## 5. Core Types

### 5.1 `CryBits.Definitions.Common.Definition` (base record)

```csharp
[MemoryPackable]
public partial record Definition : IEquatable<Definition>
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;

    [MemoryPackConstructor]
    public Definition() { Id = Guid.NewGuid(); }
    public Definition(Guid id) { Id = id; }

    public sealed override string ToString() => Name;
    public override int GetHashCode() => Id.GetHashCode();
    bool IEquatable<Definition>.Equals(Definition? other) => other != null && other.Id.Equals(Id);
}
```

- Identity is enforced by construction: `Id` is assigned `Guid.NewGuid()` in the parameterless constructor (`Definition.cs:14`), so any `new Item()` immediately has a stable identity before it is persisted.
- The type is not `abstract`, so a bare `Definition` can be instantiated.
- `GetHashCode` is `sealed override` and hashes only `Id`, but the record's synthesized `Equals(Definition?)` (generated by the compiler for `record`) compares all members of the derived type. `IEquatable<Definition>.Equals` — the explicit interface method — compares only `Id`. These are two different equality notions on the same type; both are callable depending on static type.
- `ToString()` is sealed to `Name`, so content appears by display name in logs, combo boxes, and exception messages.

Every definition-style type derives from it (`Class`, `Item`, `Npc`, `Shop`, `Map`) and is itself declared `[MemoryPackable] public partial record`. `Character` is the sole content-shaped type that does **not** derive from it.

### 5.2 `CryBits.Definitions.Catalog.DefinitionCatalog` (class)

```csharp
public class DefinitionCatalog
{
    public Dictionary<Guid, Class> Classes { get; set; } = [];
    public Dictionary<Guid, Item>  Items   { get; set; } = [];
    public Dictionary<Guid, Map>   Maps    { get; set; } = [];
    public Dictionary<Guid, Npc>   Npcs    { get; set; } = [];
    public Dictionary<Guid, Shop>  Shops   { get; set; } = [];
}
```

This is the entire lookup surface: five settable dictionaries. There is no `TryGet`, no name index, no revision counter, no add/remove API, and no thread synchronisation. Replacement of the whole dictionary is the normal mutation path — `ContentService` assigns `catalog.Classes = packet.Classes;` (`src/CryBits.Host/Services/ContentService.cs:31`) and `DataLoader` assigns from disk (`src/CryBits.Host/DataLoader.cs:17-28`). Callers use the `Get` extension (`src/CryBits.Definitions/Helpers/Extensions/DictionaryExtensions.cs:8`) which silently returns `null` for a missing id.

### 5.3 `CryBits.Definitions.Globals` (static class) and `CryBits.ServerConfig` (sealed class)

`Globals` exposes a mutable static `Config` (`Globals.cs:6`) plus compile-time constants (`Globals.cs:9-44`, table in §9). `ServerConfig` is `[MemoryPackable] public sealed partial class` with auto-properties and defaults (`ServerConfig.cs:6-19`). Only one instance exists for the process lifetime, because `Globals.Config` is initialised inline and no assignment to it exists anywhere in `src` (see §11).

### 5.4 Content definitions

All five derive from `Definition`, are `partial record`, `[MemoryPackable]`, and set a default `Name` in their constructor.

```csharp
[MemoryPackable] public partial record Class : Definition
[MemoryPackable] public partial record Item  : Definition
[MemoryPackable] public partial record Npc   : Definition
[MemoryPackable] public partial record Shop  : Definition
[MemoryPackable] public partial record Map   : Definition
```

`Class` adds a parameterless constructor that seeds `Name = "New class"` and one male/female texture (`Class.cs:22-27`); `Item` sets `"New item"` (`Item.cs:29-32`); `Npc` sets `"New Npc"` (`Npc.cs:27-30`); `Shop` sets `"New shop"` (`Shop.cs:14-17`); `Map` sets `"New map"` (`Map.cs:23-26`).

Behavioural members on definitions are limited to:

| Member | Type | Behaviour |
|---|---|---|
| `Shop.FindBought(Guid itemId)` | `ShopItem` | `Bought.First(...)`; throws `InvalidOperationException` when absent. `Shop.cs:19` |
| `Npc.IsAlly(Guid npcId)` | `bool` | `AllyIds.Contains(npcId)`. `Npc.cs:32` |
| `MapChunk.WithNextVersion()` | `MapChunk` | `this with { Version = Version + 1 }`; no callers found in `src`. `MapChunk.cs:19` |
| `TileData.IsBlocked` | `bool` | `Attribute is BlockedTile`. `TileData.cs:15` |
| `TileData.IsVisible` | `bool` | `Texture > 0`. `TileData.cs:17` |
| `ChunkCoord.ToString()` | `string` | `"{X},{Y}"`. `ChunkCoord.cs:8` |
| `ChunkCoord` implicit op | `(short,short) → ChunkCoord` | Enables `map.Chunks[(x, y)]`. `ChunkCoord.cs:10-11` |

### 5.5 Map composition types

```csharp
[MemoryPackable] public sealed partial record MapChunk(
    short X, short Y, long Version,
    TileData[,]? Tiles = null,
    WeatherType? WeatherOverride = null,
    FogConfig? FogOverride = null,
    byte? LightingOverride = null)
{ [MemoryPackConstructor] public MapChunk() : this(0, 0, 0) { } }

[MemoryPackable] public sealed partial record FogConfig(
    byte Texture, sbyte SpeedX, sbyte SpeedY, byte Alpha)
{ [MemoryPackConstructor] public FogConfig() : this(0, 0, 0, 255) { } }

[MemoryPackable] public sealed partial record TileData(
    byte Texture, int SourceX, int SourceY, bool IsAutoTile,
    TileAttributeUnion Attribute, Layer Layer = Layer.Ground);
```

`TileData[,]` is a rectangular 2-D array; `Tiles` is nullable, and consumers treat `null` as "chunk metadata only" (`src/CryBits.Host/Replication/ChunkPayloadBuilder.cs:26-27`, `src/CryBits.Client/Network/Handlers/MapHandler.cs:85-98`).

`TileAttributeUnion` is a `[MemoryPackable] partial record` with five `[MemoryPackUnion]` members:

```csharp
[MemoryPackUnion(0, typeof(NoAttribute))]
[MemoryPackUnion(1, typeof(BlockedTile))]
[MemoryPackUnion(2, typeof(WarpTile))]
[MemoryPackUnion(3, typeof(SpawnTile))]
[MemoryPackUnion(4, typeof(ItemTile))]
public abstract partial record TileAttributeUnion;

public sealed partial record WarpTile(Guid TargetMapId, int TargetX, int TargetY) : TileAttributeUnion;
public sealed partial record SpawnTile(byte Zone) : TileAttributeUnion;
public sealed partial record ItemTile(Guid ItemId, int Amount) : TileAttributeUnion;
```

Note the default-nullability of `TileData.Attribute` in the positional constructor: `TileAttributeUnion` is non-nullable but has no default, so MemoryPack deserialization of a missing/corrupt tag and any direct construction must supply one; the union tag is a 2-byte MemoryPack union header on the wire (§7).

### 5.6 `TileAttribute` enum vs `TileAttributeUnion`

`Maps/TileAttribute.cs` declares **two unrelated representations** of the same concept:

| Type | Kind | Members | Used by |
|---|---|---|---|
| `TileAttributeUnion` + 5 subtypes | class hierarchy | `NoAttribute`, `BlockedTile`, `WarpTile` (target map/x/y), `SpawnTile` (zone), `ItemTile` (item/amount) | `TileData.Attribute`, chunk persistence, all replication |
| `TileAttribute` | enum | `None=0`, `Block=1`, `Warp=2`, `Item=3` | the tile **palette** — a `byte Attribute` per source cell on a tile graphic, cast back to the enum by the editor (`src/CryBits.Editors/Graphics/Renderers/TileRenderer.cs:56`, `src/CryBits.Editors/Forms/Tiles/EditorTilesWindow.axaml.cs:93`) |

The enum is not a member of `TileData`, and `TileData.Attribute` is not derived from it. The two use different encodings (5-valued hierarchy with payload vs 4-valued byte).

## 6. Execution Model / Control Flow

Definitions are passive data. No thread, timer, or event loop lives in this assembly. The only executable code paths are:

1. **Construction** — `new Item()` / `new Class()` / … assigns `Guid.NewGuid()` via `Definition()` and then a default `Name` in the derived constructor. This is how the editors create new content (`src/CryBits.Editors/Forms/Items/ItemEditorViewModel.cs`, `.../Npcs/NpcEditorViewModel.cs`) and how `SeedCommand` builds the sample world (`src/CryBits.Server/Commands/SeedCommand.cs:144,158,162-197`).
2. **Copy-with** — `Map` is copied with `map with { Chunks = [] }` to strip chunks before sending to non-editors (`src/CryBits.Host/Network/Senders/ContentSender.cs:16,23`), and `MapChunk` with `chunk with { Version = ... }` when merging a received chunk (`src/CryBits.Client/Network/Handlers/MapHandler.cs:91-98`). Record `with` performs a shallow member-wise copy: the `Chunks` dictionary reference is replaced wholesale, and tile arrays are shared, not cloned.
3. **Lookup** — `catalog.<Kind>.Get(guid)` during spawn (`src/CryBits.Simulation/Spawners/NpcSpawner.cs:19`), combat (`src/CryBits.Simulation/Systems/Combat/CombatSystem.cs:146`), shops (`src/CryBits.Simulation/Systems/Shops/ShopSystem.cs:46`), inventory (`src/CryBits.Simulation/Systems/Inventory/InventorySystem.cs:228`).
4. **Computed flags** — `TileData.IsVisible` / `IsBlocked` evaluated per tile per frame by the tilemap renderer (`src/CryBits.Client/Rendering/Map/TilemapRenderer.cs:53`) and the NPC spawn search (`src/CryBits.Simulation/Spawners/NpcSpawner.cs:45-57`).

Content life cycle, with the owning subsystem noted:

```
editor edit ──► Protocol.Write*Packet (MemoryPack) ──► ContentService.Write* (access check only)
                                                            │
                                                            ├─► catalog.<Kind> = packet.<Kind>
                                                            └─► ContentRepository.SaveAll / MapRepository.SaveAllMaps (JSON + .chunk)
server start ──► DataLoader.LoadAll() ──► catalog.<Kind> = LoadAll<Kind>().ToDictionary(x => x.Id)
runtime      ──► Simulation spawners / systems read catalog (read-only by convention)
```

The catalog is populated by replacement, never by incremental update (`src/CryBits.Host/DataLoader.cs:17-28`, `src/CryBits.Host/Services/ContentService.cs:31-32,47-48,74-75,90-91,106-107`). Consequently any consumer holding a reference to the old dictionary keeps reading stale content until it re-reads `catalog.<Kind>`.

## 7. Data Model

### 7.1 Serialization attributes and their consequences

Every type that can cross the wire or be chunk-persisted is `[MemoryPackable]`:

| Type | `[MemoryPackable]` | `[MemoryPackConstructor]` | Other |
|---|---|---|---|
| `Definition` | yes | yes (parameterless) | — |
| `Class`, `Item`, `Npc`, `Shop`, `Map` | yes (inherited base + own) | no (implicit parameterless) | `Map.Chunks` has `[JsonIgnore]` |
| `Character` | **no** | — | JSON only |
| `ServerConfig` | yes | no | never serialized in `src` |
| `MapChunk`, `FogConfig` | yes | yes (parameterless defaults) | positional records |
| `TileAttributeUnion` + 5 subtypes | yes | no | `MemoryPackUnion(0..4)` |
| `TileData`, `ChunkCoord`, `NpcDrop`, `ShopItem`, `MapNpc`, `ItemSlot` | yes | no | `ItemSlot`/`ChunkCoord` are structs |
| `HotbarSlot`, `TradeSlot` | **no** | — | cannot appear inside a MemoryPack payload |
| enums (`Access`, `Direction`, `Moral`, `Layer`, `WeatherType`, `ItemType`, `BindOn`, `Equipment`, `Rarity`, `SlotType`, `Behaviour`, `MovementStyle`, `Vital`, `Attribute`, `Gender`, `Message`, `TextAlign`, `TradeStatus`) | n/a | — | `Gender` is `: byte`; all others are `int`-backed |

Consequences that follow directly from the attributes:

- **No `[MemoryPackOrder]` anywhere in the assembly** (verified by grep). Member order on the wire is therefore *declaration order*, with base-class members (`Id`, `Name`) first because MemoryPack serialises the base formatter first for `Item`/`Class`/`Npc`/`Shop`/`Map`. Renaming is safe; reordering or inserting a property changes the byte layout of every content packet and of `.chunk` files.
- **`Id` and `Name` are transmitted with every definition.** `Definition` declares both as ordinary properties, so a class payload is `Guid` + `string` + class fields; the full item/NPC/shop/class catalogs are re-sent on login, on join, and on every editor write (see the Protocol document's packet table).
- **`Map.Chunks` is carried by MemoryPack but omitted from JSON.** `[JsonIgnore]` (`Map.cs:19`) applies only to `System.Text.Json`, used by `ContentRepository`/`MapRepository`; `MapRepository.SaveMap` writes the manifest with `map with { Chunks = [] }` and chunks separately (`src/CryBits.Persistence/Repositories/MapRepository.cs:30-38`). MemoryPack has no ignore attribute here, so `MapPacket`/`MapsPacket` include chunks unless the sender strips them — which `ContentSender` does for non-editors (`src/CryBits.Host/Network/Senders/ContentSender.cs:16,23`).
- **`Character` is not MemoryPackable**, so it can never be embedded in a packet; it is persisted as a JSON string in `characters.data` (`src/CryBits.Persistence/Models/CharacterModel.cs:11`, `src/CryBits.Persistence/Repositories/CharacterRepository.cs:16,38`).
- **`HotbarSlot`/`TradeSlot` lack attributes**, so `Character.HotbarTypes`/`HotbarSlots` are flattened to `byte[]` and trade offers are flattened to `PacketsTradeOfferItem` on the wire (see the Protocol document).

### 7.2 Field tables

#### Definition (base, inherited by Class/Item/Npc/Shop/Map)

| Field | Type | Default | Meaning |
|---|---|---|---|
| `Id` | `Guid` | `Guid.NewGuid()` | Primary identity; catalog key, filename, foreign-key target. |
| `Name` | `string` | `""` (subclasses set "New …") | Display name and `ToString()`. Not unique, not validated. |

#### Character (`Characters/Character.cs`)

| Field | Type | Default | Meaning |
|---|---|---|---|
| `Name` | `string` | `""` | Character name (unique per account in `characters` table). |
| `ClassId` | `Guid` | `Guid.Empty` | `Class.Id`; `Guid.Empty` if absent. |
| `Gender` | `Gender` | `Male` (0) | Chooses male/female texture list. |
| `TextureNum` | `short` | `0` | Index into the class texture list. |
| `Level` | `short` | `1` | Character level. |
| `Experience` | `int` | `0` | Accumulated XP. |
| `Points` | `byte` | `0` | Unspent attribute points. |
| `Attributes` | `short[]` | `[]` | Per-attribute values; consumers index by `Attribute` (`Count` = 5). Length is not enforced at construction. |
| `MapId` | `Guid` | `Guid.Empty` | Saved map. |
| `X`, `Y` | `int` | `0` | Saved tile position. |
| `Direction` | `byte` | `0` | Facing as a raw byte, not the `Direction` enum. |
| `Hp`, `Mp` | `short` | `0` | Saved vitals. |
| `InventoryIds` | `Guid[]` | `[]` | `MaxInventory` slots; writers allocate 30 (`src/CryBits.Host/Services/CharacterService.cs:80-81,205-206`). |
| `InventoryAmounts` | `short[]` | `[]` | Parallel to `InventoryIds`. |
| `Equipment` | `Guid[]` | `[]` | `Equipment.Count` (5) slots indexed by `Item.EquipType`. |
| `HotbarTypes` | `byte[]` | `[]` | `MaxHotbar` (10) raw `SlotType` bytes. |
| `HotbarSlots` | `byte[]` | `[]` | `MaxHotbar` raw slot indices. |

#### Class

| Field | Type | Default | Meaning |
|---|---|---|---|
| `Description` | `string` | `""` | Flavour text. |
| `TextureMale` | `IList<short>` | `[1]` | Male sprite texture indices. |
| `TextureFemale` | `IList<short>` | `[1]` | Female sprite texture indices. |
| `SpawnMapId` | `Guid` | `Guid.Empty` | Starting map. |
| `SpawnDirection` | `byte` | `0` | Starting facing byte. |
| `SpawnX`, `SpawnY` | `int` | `0` | Starting tile. |
| `Vital` | `short[2]` | zeros | Base HP/MP, indexed by `Vital`; combined with Vitality/Intelligence and level by `VitalFormulas.MaxVital` (`src/CryBits.Simulation/Spawners/PlayerSpawner.cs:20-27`). |
| `Attribute` | `short[5]` | zeros | Indexed by `Attribute`; copied into `Character.Attributes` (`src/CryBits.Host/Services/CharacterService.cs:73`). |
| `Item` | `IList<ItemSlot>` | `[]` | Starting items, in grant order; equipment items fill their slot first (`CharacterService.cs:87-102`). |

#### Item

| Field | Type | Default | Meaning |
|---|---|---|---|
| `Description` | `string` | `""` | Tooltip text. |
| `Texture` | `short` | `0` | Index into the item texture list (`src/CryBits.Client/Spawners/GroundItemSpawner.cs:14`). |
| `Type` | `ItemType` | `None` | `Equipment` / `Potion` gate the fields below. |
| `Stackable` | `bool` | `false` | Whether amounts accumulate. |
| `Bind` | `BindOn` | `None` | Bind trigger. |
| `Rarity` | `Rarity` | `Common` | Tooltip colour (`src/CryBits.Client/UI/Game/Views/TooltipView.cs:41-46`). |
| `ReqLevel` | `short` | `0` | Level requirement. |
| `ReqClassId` | `Guid?` | `null` | Class restriction; `null` = any (`src/CryBits.Simulation/Systems/Inventory/InventorySystem.cs:228`). |
| `PotionExperience` | `int` | `0` | XP granted on use. |
| `PotionVital` | `short[2]` | zeros | HP/MP restored, indexed by `Vital`. |
| `EquipType` | `byte` | `0` | Index into `Equipment`; used unchecked as an array index (`CharacterService.cs:92`, `EquipmentSystem.cs:37`). |
| `EquipAttribute` | `short[5]` | zeros | Attribute bonuses, indexed by `Attribute`. |
| `WeaponDamage` | `short` | `0` | Base damage when equipped in `Equipment.Weapon` (`src/CryBits.Simulation/Systems/Combat/CombatSystem.cs:141-146`). |

#### Npc

| Field | Type | Default | Meaning |
|---|---|---|---|
| `SayMsg` | `string` | `""` | Line emitted as chat when the NPC attacks on sight (`src/CryBits.Simulation/Systems/Npc/NpcBrainSystem.cs:137-138`). |
| `Texture` | `short` | `0` | Character texture index (`src/CryBits.Client/Spawners/NpcSpawner.cs:19`). |
| `Behaviour` | `Behaviour` | `Friendly` | AI mode; `ShopKeeper` is also used for PvP protection (`CombatSystem.cs:80`). |
| `SpawnTime` | `byte` | `0` | Respawn delay in seconds (`src/CryBits.Simulation/Systems/Spawning/NpcRespawnSystem.cs:26`). |
| `Sight` | `byte` | `0` | Aggro radius in tiles (`NpcBrainSystem.cs:106,132`). |
| `Experience` | `int` | `0` | XP awarded on kill. |
| `Vital` | `short[2]` | zeros | HP/MP, used as current and max (`src/CryBits.Simulation/Spawners/NpcSpawner.cs:31-34`). |
| `Attribute` | `short[5]` | zeros | Combat attributes. |
| `Drop` | `IList<NpcDrop>` | `[]` | Loot table. |
| `AttackNpc` | `bool` | `false` | Whether it also attacks other NPCs (`NpcBrainSystem.cs:143`). |
| `AllyIds` | `List<Guid>` | `[]` | NPC ids it will not attack. |
| `Movement` | `MovementStyle` | `MoveRandomly` | Idle movement pattern. |
| `FleeHealth` | `byte` | `0` | HP percentage at which it flees (`NpcBrainSystem.cs:58`). |
| `ShopId` | `Guid` | `Guid.Empty` | Shop opened by a `ShopKeeper` (`ShopSystem.cs:46`). |

#### NpcDrop / ShopItem

| Type | Field | Type | Default | Meaning |
|---|---|---|---|---|
| `NpcDrop` | `ItemId` | `Guid` | ctor arg | Item to drop. |
| | `Amount` | `short` | ctor arg | Quantity. |
| | `Chance` | `byte` | ctor arg | Roll threshold; range not validated. |
| `ShopItem` | `ItemId` | `Guid` | ctor arg | Stocked item. |
| | `Amount` | `short` | ctor arg | Stack size. |
| | `Price` | `short` | ctor arg | Unit price in `Shop.CurrencyId` units. |

#### Shop

| Field | Type | Default | Meaning |
|---|---|---|---|
| `CurrencyId` | `Guid` | `Guid.Empty` | Item used as money; `Guid.Empty` disables buying (`src/CryBits.Simulation/Systems/Shops/ShopSystem.cs:75`). |
| `Bought` | `IList<ShopItem>` | `[]` | Items the player can buy (naming is from the shop's perspective: "bought *by* the player"). |
| `Sold` | `IList<ShopItem>` | `[]` | Items the shop will purchase from the player. |

#### Map

| Field | Type | Default | Meaning |
|---|---|---|---|
| `Moral` | `Moral` | `Pacific` | `Pacific` blocks player-vs-player damage (`CombatSystem.cs:66`). |
| `Panorama` | `byte` | `0` | Background texture index; `0` = none (`src/CryBits.Client/Rendering/Map/TilemapRenderer.cs:72-74`). |
| `Music` | `string` | `""` | Music filename; empty stops music (`src/CryBits.Client/Network/Handlers/MapHandler.cs:66-69`). |
| `ColorArgb` | `int` | `-1` | Tint applied to the tilemap; RGB channels only (`TilemapRenderer.cs:24`). |
| `DefaultWeather` | `WeatherType` | `None` | Map-wide weather. |
| `DefaultFog` | `FogConfig?` | `null` | Map-wide fog; `null` = none (`MapHandler.cs:64`). |
| `DefaultLighting` | `byte` | `100` | Read only by the editor property model; no runtime read found (`src/CryBits.Editors/Forms/Maps/Models/MapProperties.cs:148-149`). |
| `Chunks` | `Dictionary<ChunkCoord, MapChunk>` | `{}` | Tile data keyed by chunk coordinate; `[JsonIgnore]`. |
| `Npc` | `IList<MapNpc>` | `[]` | Spawn placements; index is the NPC's identity on this map. |

#### MapChunk

| Field | Type | Default | Meaning |
|---|---|---|---|
| `X`, `Y` | `short` | `0` | Chunk coordinate, duplicated with the dictionary key. |
| `Version` | `long` | `0` | Monotonic revision; `-1` means "evict". |
| `Tiles` | `TileData[,]?` | `null` | Rectangular tile grid; `null` = metadata only. |
| `WeatherOverride` | `WeatherType?` | `null` | Per-chunk weather override (`src/CryBits.Client/Systems/Map/LightningSystem.cs:28-29`). |
| `FogOverride` | `FogConfig?` | `null` | Per-chunk fog override. |
| `LightingOverride` | `byte?` | `null` | Per-chunk lighting override. |

#### MapNpc

| Field | Type | Default | Meaning |
|---|---|---|---|
| `NpcId` | `Guid` | `Guid.Empty` | `Npc.Id` to spawn. |
| `Zone` | `byte` | `0` | Zone index; written by the editor, never read outside `Definitions` (grep: no consumer). |
| `Spawn` | `bool` | `false` | When `true`, use the fixed `X`/`Y` below; when `false`, search the map for a free tile (`src/CryBits.Simulation/Spawners/NpcSpawner.cs:45`). |
| `X`, `Y` | `int` | `0` | Fixed tile position. |

#### TileData

| Field | Type | Default | Meaning |
|---|---|---|---|
| `Texture` | `byte` | ctor arg | Tile texture index; `0` = empty (`IsVisible`). |
| `SourceX`, `SourceY` | `int` | ctor arg | Source cell in the texture, multiplied by `Grid` when rendered (`src/CryBits.Client/Rendering/Map/TilemapRenderer.cs:58`). |
| `IsAutoTile` | `bool` | ctor arg | Resolve source cell from neighbours instead of `SourceX/Y`. |
| `Attribute` | `TileAttributeUnion` | ctor arg | Behaviour: none/blocked/warp/spawn/item. |
| `Layer` | `Layer` | `Ground` | `Ground` drawn beneath entities, `Fringe` above (`TilemapRenderer.cs:53`). |

#### Tile attribute unions

| Subtype | Union tag | Fields | Meaning |
|---|---|---|---|
| `NoAttribute` | 0 | — | Passable, inert. |
| `BlockedTile` | 1 | — | Impassable; `TileData.IsBlocked`. |
| `WarpTile` | 2 | `Guid TargetMapId`, `int TargetX`, `int TargetY` | Map transition. |
| `SpawnTile` | 3 | `byte Zone` | Zone spawn point. |
| `ItemTile` | 4 | `Guid ItemId`, `int Amount` | Ground item source. |

#### ChunkCoord / FogConfig / slots

| Type | Field | Type | Default | Meaning |
|---|---|---|---|---|
| `ChunkCoord` | `X`,`Y` | `short` | ctor | Chunk grid coordinate; struct, value equality, `"x,y"`. |
| `FogConfig` | `Texture` | `byte` | `0` | Fog texture index; `0` disables (`src/CryBits.Client/Spawners/FogSpawner.cs:15`). |
| | `SpeedX` | `sbyte` | `0` | Horizontal drift, signed. |
| | `SpeedY` | `sbyte` | `0` | Vertical drift, signed. |
| | `Alpha` | `byte` | `255` | Opacity. |
| `ItemSlot` | `ItemId` | `Guid` | ctor | Item reference. |
| | `Amount` | `short` | ctor | Quantity. |
| `HotbarSlot` | `Type` | `SlotType` | ctor | Item or empty. |
| | `Slot` | `short` | ctor | Index into the chosen container. |
| `TradeSlot` | `SlotNum` | `short` | `0` | Inventory slot reserved in the offer. |
| | `Amount` | `short` | `0` | Quantity offered. |

### 7.3 Enums (declaration order = numeric value)

| Enum | Values | Backing | Notes |
|---|---|---|---|
| `Access` | `None=0`, `Editor=1`, `Administrator=2` | int | Only `>= Editor` is checked for content writes (`src/CryBits.Host/Services/ContentService.cs:25`). |
| `Direction` | `Up=0`, `Down=1`, `Left=2`, `Right=3`, `Count=4` | int | `Count` is a valid enum member, not `[Flags]`. |
| `Movement` | `Stopped`, `Walking`, `Moving` | int | Client-side animation/movement state. |
| `Moral` | `Pacific`, `Dangerous` | int | Map PvP flag. |
| `Layer` | `Ground`, `Fringe` | int | Draw order. |
| `WeatherType` | `None`, `Rain`, `Thunder`, `Snow` | int | `Thunder` shares rain particles (`src/CryBits.Client/Systems/Map/WeatherSpawnSystem.cs:27`). |
| `ItemType` | `None`, `Equipment`, `Potion` | int | Drives which item fields are meaningful. |
| `BindOn` | `None`, `Pickup`, `Equip`, `Count` | int | `Count` used to size editor combo boxes. |
| `Equipment` | `Weapon`, `Armor`, `Helmet`, `Shield`, `Amulet`, `Count` | int | Also the equipment array length. |
| `Rarity` | `Common`, `Uncommon`, `Rare`, `Epic`, `Legendary`, `Count` | int | Colour mapping is hard-coded in the client. |
| `SlotType` | `None`, `Item` | int | Hotbar content. |
| `Behaviour` | `Friendly`, `AttackOnSight`, `AttackWhenAttacked`, `ShopKeeper` | int | NPC AI switch. |
| `MovementStyle` | `MoveRandomly`, `TurnRandomly`, `StandStill` | int | NPC idle behaviour. |
| `Vital` | `Hp`, `Mp`, `Count` | int | Array length 2 for `Class.Vital`, `Npc.Vital`, `Item.PotionVital`. |
| `Attribute` | `Strength`, `Resistance`, `Intelligence`, `Agility`, `Vitality`, `Count` | int | Array length 5. |
| `Gender` | `Male`, `Female` | **byte** | Only byte-backed enum in the assembly. |
| `Message` | `Local`, `Map`, `Global`, `Private` | int | Chat scope discriminator. |
| `TextAlign` | `Left`, `Center`, `Right` | int | Renderer-only. |
| `TradeStatus` | `Waiting`, `Confirmed`, `Accepted`, `Declined` | int | Cast from/to `byte` on the wire (`src/CryBits.Protocol/Packets/Server/TradeServerPackets.cs:20`). |

### 7.4 Persistence of definitions

| Concern | Mechanism | Evidence |
|---|---|---|
| Non-map content | One JSON file per definition at `Content/<TypeName>/<Id>.json`, camelCase, indented | `src/CryBits.Persistence/Repositories/ContentRepository.cs:35-49`, `src/CryBits.Persistence/Serialization/JsonConfig.cs:5-11` |
| Maps | `Content/Map/<Id>/manifest.json` (JSON, chunks stripped via `with`) + `Content/Map/<Id>/chunks/<x>_<y>.chunk` (MemoryPack `MapChunk`) | `src/CryBits.Persistence/Repositories/MapRepository.cs:23-38,98-102` |
| Chunk reload | Chunk key is taken from the **filename**, not from `MapChunk.X/Y` | `MapRepository.cs:73-81` |
| Characters | JSON string in SQLite `characters.data` | `src/CryBits.Persistence/Models/CharacterModel.cs:11`, `CharacterRepository.cs:16,38` |
| Content identity on disk | `Definition.Id` in the filename/directory name | `ContentRepository.cs:48`, `MapRepository.cs:98-99` |

`Map.Chunks` is dropped from JSON by `[JsonIgnore]`; `MapChunk` itself carries `TileData[,]` and is written only as MemoryPack.

## 8. Contracts & Boundaries

Public surface consumed outside the assembly:

| Contract | Consumers | Evidence |
|---|---|---|
| `Definition` base (generic constraint) | `ContentRepository.Load/LoadAll/Save/SaveAll/DirectoryFor/PathFor` | `src/CryBits.Persistence/Repositories/ContentRepository.cs:11,19,31,39,45,48` |
| `DefinitionCatalog` (5 dictionaries) | `CryBits.Simulation.World.Catalog`, host services, client/editor UI | injected singleton at `src/CryBits.Server/Program.cs:68`; `world.Catalog.Npcs.Get(...)` at `NpcSpawner.cs:19` |
| `Definition.Id` / `.Name` | persistence paths, chat/UI labels, `ToString()` | §7.4 |
| `Character` record | character repository, host `CharacterService`, client `PlayerSpawner` | `src/CryBits.Host/Services/CharacterService.cs:64-104,189-227` |
| `Globals` constants and `Config` | client rendering, editor layout, host limits, transport startup | `src/CryBits.Server/Server.cs:53`, `src/CryBits.Client.Framework/Network/Connection.cs:42` |
| `ChatColors` ints | `CryBits.Simulation` chat/combat/shop systems | `src/CryBits.Simulation/Systems/Chat/ChatSystem.cs:34-66` |
| Map/chunk types | Protocol packets, host replication, client map handler, editors | `src/CryBits.Protocol/Packets/Server/ChunkPackets.cs:1-17`, `src/CryBits.Host/Replication/ChunkPayloadBuilder.cs:10-29` |
| `Gender`, `Vital`, `Attribute`, `Equipment`, `ItemType`, `BindOn`, `Rarity`, `SlotType`, `Direction`, `Movement`, `Message`, `TextAlign`, `TradeStatus`, `Access`, `Moral`, `Layer`, `WeatherType` | respectively client UI, simulation, editors, protocol payloads | grep of `using CryBits.Definitions.*` across `src` |

Boundary characteristics:

- **No interfaces.** Nothing in the assembly is abstracted behind an interface; consumers bind directly to concrete records, so the record shape *is* the contract.
- **Mutable contract.** `DefinitionCatalog` exposes `get; set;` dictionaries, and `Definition` exposes `get; set;` members. Any consumer can mutate any definition in place; there is no copy-on-read or freeze step.
- **Serialization formats leak into the model.** The `[MemoryPackable]`, `[MemoryPackUnion]`, `[MemoryPackConstructor]` and `[JsonIgnore]` attributes on model types determine both the network ABI and the on-disk format; adding a property changes both.
- **No `InternalsVisibleTo`.** Everything above is public, including `ServerConfig` and the helper extension.
- **Namespace split.** `ServerConfig` is in `CryBits`, everything else in `CryBits.Definitions.*`; `RootNamespace` is `CryBits.Definitions` (`CryBits.Definitions.csproj:5`).
- **No SFML/Avalonia/Net types in public signatures.** Enums are hand-rolled (e.g. `TileAttributeUnion` instead of a tagged struct), colours are `int` (`ChatColors`, `Map.ColorArgb`), and positions are `int`/`short`. The only BCL types exposed are `Guid`, `string`, arrays, `IList<T>`, `List<T>`, `Dictionary<,>`.

### No stable numeric ids

Verification result: **there are no stable numeric ids anywhere in the content model.** Every cross-reference is a `Guid` pointing at a `Definition.Id`:

| Reference | Field | Evidence |
|---|---|---|
| Character → class | `Character.ClassId` (`Guid`) | `Characters/Character.cs:6` |
| Character → map | `Character.MapId` (`Guid`) | `Characters/Character.cs:13` |
| Class → spawn map | `Class.SpawnMapId` (`Guid`) | `Classes/Class.cs:14` |
| Class → starting items | `ItemSlot.ItemId` (`Guid`) | `Slots/ItemSlot.cs:5` |
| Item → required class | `Item.ReqClassId` (`Guid?`) | `Items/Item.cs:20` |
| Npc → drops / shop / allies | `NpcDrop.ItemId`, `Npc.ShopId`, `Npc.AllyIds` (`Guid`) | `Npcs/NpcDrop.cs:8`, `Npcs/Npc.cs:21,25` |
| Shop → currency / stock | `Shop.CurrencyId`, `ShopItem.ItemId` (`Guid`) | `Shops/Shop.cs:9`, `Shops/ShopItem.cs:8` |
| Map → NPC | `MapNpc.NpcId` (`Guid`) | `Maps/MapNpc.cs:8` |
| Tile → map/item | `WarpTile.TargetMapId`, `ItemTile.ItemId` (`Guid`) | `Maps/TileAttribute.cs:20-33` |

Ordering positions that look like ids are **array indices**, not identities: `Map.Npc` list index is the NPC's per-map handle (`NpcState.Index`, `src/CryBits.Simulation/Spawners/NpcSpawner.cs:26`), `Character.TextureNum` indexes a class texture list, `Item.Texture`/`Npc.Texture`/`TileData.Texture`/`FogConfig.Texture` index runtime texture lists, and `Item.EquipType` indexes the `Equipment` slot array. Renaming or reordering these arrays/texture folders changes behaviour without any migration.

The catalog is keyed by `Guid`, but the key is not derived from the entity: `DataLoader` keys by `entity.Id` (`src/CryBits.Host/DataLoader.cs:17-28`), while `ContentService` accepts whatever dictionary the editor sent, only checking access level (`src/CryBits.Host/Services/ContentService.cs:31`). A dictionary whose key differs from `definition.Id` is therefore representable.

### Data-integrity story: none in this assembly

No definition type validates a field, enforces a required value, checks a reference, or normalises input. The only integrity-adjacent behaviours are:

| Behaviour | Where | What happens on bad input |
|---|---|---|
| Referenced id missing | `DictionaryExtensions.Get` | Returns `default` (`null`) and callers usually `return` silently (`src/CryBits.Host/Services/CharacterService.cs:61-62`, `NpcSpawner.cs:20`, `ShopHandler.cs:14-16`). |
| Shop entry missing | `Shop.FindBought` | Throws `InvalidOperationException` from `First()` (`src/CryBits.Definitions/Shops/Shop.cs:19`). |
| `EquipType` out of range | `CharacterService.cs:92`, `EquipmentSystem.cs:37` | Raw array index; would throw `IndexOutOfRangeException`. |
| `Attributes`/`Vital` array shorter than enum `Count` | `CharacterService.cs:73`, `NpcSpawner.cs:31-34` | Raw index; would throw. |
| Duplicate `Id` on load | `ToDictionary(x => x.Id)` (`DataLoader.cs:17-28`) | Throws `ArgumentException` at startup. |
| Duplicate `Id` from editor | dictionary assignment (`ContentService.cs:31`) | Later entries win / duplicate keys impossible by definition of `Dictionary`. |
| `ChunkCoord` key vs `MapChunk.X/Y` disagreement | `MapRepository.cs:73-81` | Key from filename, payload keeps its own `X/Y`; both survive. |

## 9. Configuration & Tunables

### `Globals` constants

| Setting | Location | Default | Effect |
|---|---|---|---|
| `Grid` | `Globals.cs:9` | `32` | Pixels per tile; used for all tile↔world conversions. |
| `MaxInventory` | `Globals.cs:12` | `30` | Inventory array length in `Character` and `InventoryState`. |
| `MaxHotbar` | `Globals.cs:14` | `10` | Hotbar array length. |
| `AttackSpeed` | `Globals.cs:17` | `750` (ms) | Client attack animation/cooldown divisor; server uses a separate `AttackSpeedTicks = 15` in `src/CryBits.Simulation/SimulationConstants.cs:6`. |
| `WalkSpeedPixelsPerSecond` | `Globals.cs:22` | `60f` | Walk speed. |
| `RunSpeedPixelsPerSecond` | `Globals.cs:27` | `90f` | Run speed. |
| `ScreenWidth` | `Globals.cs:30` | `800` | Client window/view width; also used by editor renderers. |
| `ScreenHeight` | `Globals.cs:32` | `608` | Client window/view height. |
| `MaxRainParticles` | `Globals.cs:35` | `100` | Rain particle cap (`src/CryBits.Client/Systems/Map/WeatherSpawnSystem.cs:27`). |
| `MaxSnowParticles` | `Globals.cs:37` | `635` | Snow particle cap (same line). |
| `MaxWeatherIntensity` | `Globals.cs:39` | `10` | **No reference outside `Globals.cs`.** |
| `SnowMovement` | `Globals.cs:41` | `10` | Snow horizontal amplitude (`src/CryBits.Client/Systems/Map/WeatherSimulationSystem.cs:84-86`). |
| `MaxZones` | `Globals.cs:44` | `20` | Editor numeric-up-down maximum (`src/CryBits.Editors/Forms/Maps/Panes/ZonesPane.axaml.cs:13`, `NpcPane.axaml.cs:14`); not enforced by `MapNpc.Zone`. |

### `ServerConfig` fields

| Setting | Default | Read by |
|---|---|---|
| `GameName` | `"CryBits"` | Connection key for LiteNetLib (`src/CryBits.Client.Framework/Network/Connection.cs:42`; `src/CryBits.Server/Server.cs:54`). |
| `WelcomeMessage` | `"Welcome to CryBits."` | `ChatSender.Message` on join (`src/CryBits.Host/Services/CharacterService.cs:272`). |
| `Port` | `7001` | `transport.Start` (`src/CryBits.Server/Server.cs:53-54`) and client connect. |
| `MaxPlayers` | `15` | Connection-request admission (`src/CryBits.Transport/Udp/UdpTransport.cs:25`). |
| `MaxCharacters` | `3` | Character-creation limit (`src/CryBits.Host/Services/CharacterService.cs:125`). |
| `MaxPartyMembers` | `3` | Party size limit (party service). |
| `NumPoints` | `3` | Points granted per level (progression system). |
| `MaxNameLength` / `MinNameLength` | `12` / `3` | Account and character name checks (`AuthService.cs:106`, `CharacterService.cs:46`). |
| `MaxPasswordLength` / `MinPasswordLength` | `12` / `3` | Registration password checks (`AuthService.cs:114`). |

Both `Globals.cs:5` and `ServerConfig.cs:5` document that values come from `settings.json`, but no reader or writer for that file exists in `src` (see §11).

## 10. Extension Points

### Add a new content definition type

1. Create `src/CryBits.Definitions/<Folder>/<Name>.cs` as `[MemoryPackable] public partial record <Name> : Definition` with a parameterless constructor that sets `Name`.
2. Add every persistable field as `{ get; set; }` with an initializer; the field order becomes the MemoryPack layout — append new fields, do not reorder.
3. Add `Dictionary<Guid, <Name>> <Names> { get; set; } = [];` to `DefinitionCatalog` (`Catalog/DefinitionCatalog.cs:11-15`).
4. `ContentRepository` is generic over `Definition` and needs no change (`ContentRepository.cs:11,31`).
5. Add load wiring in `src/CryBits.Host/DataLoader.cs:17-28` (`ToDictionary(x => x.Id, x => x)`).
6. Add a `Write<Name>sPacket`/`Request<Name>sPacket` in `src/CryBits.Protocol/Packets/Client/ContentClientPackets.cs` and a `<Name>sPacket` in `.../Server/ContentServerPackets.cs`, then extend `IClientPacket`/`IServerPacket` union tags with **new, never-reused** tag numbers (`Packets/Client/IClientPacket.cs:6-24`, `Packets/Server/IServerPacket.cs:6-30`).
7. Add `Write`/`Request` handlers in `src/CryBits.Host/Services/ContentService.cs` and sender methods in `src/CryBits.Host/Network/Senders/ContentSender.cs`.
8. Register a client/editor handler class annotated `[PacketHandler]` and pass it to the dispatcher (`src/CryBits.Client/Network/Handlers/ContentHandler.cs`, registered at `src/CryBits.Client/Game.cs:51`; `src/CryBits.Editors/Network/Handlers/ContentHandler.cs`, registered at `src/CryBits.Editors/Program.cs:37`).
9. Add editor UI + persistence save call (`ContentRepository.SaveAll` / `MapRepository.SaveAllMaps`).

### Add a field to an existing definition

1. Append the property to the record (never insert before existing ones), give it a default.
2. If it is a reference, store the `Guid` (never a direct object reference) to match the existing flattening convention.
3. If it is sent over the wire, no Protocol change is needed — the definition is embedded in content packets — but the `.json` files on disk simply gain the property and older files read it as default.
4. If it needs runtime effect, read it from the catalog at the consumer (`Simulation` systems/spawners or client renderers); the Definitions assembly itself stays passive.

### Add a new tile attribute kind

1. Add a `sealed partial record` subtype in `Maps/TileAttribute.cs` deriving from `TileAttributeUnion`.
2. Add a `[MemoryPackUnion(n, typeof(...))]` line with the next unused tag (currently `0..4`).
3. Update the editor attribute pane (`src/CryBits.Editors/Forms/Maps/Panes/AttributesPane.axaml.cs:36`) and any switch over the union.

## 11. Cross-Cutting Observations

- **Two equality semantics on every definition.** `Definition.GetHashCode()` and `IEquatable<Definition>.Equals` use `Id` only (`Common/Definition.cs:24,26`), while compiler-generated record equality compares all members (including `Name` and every subclass field). `a.Equals(b)` therefore depends on the static type used at the call site; using `Definition` objects as hash keys is not consistent with record equality.
- **Two tile-attribute representations.** `TileAttribute` (byte enum, tile-palette default per source cell) and `TileAttributeUnion` (5-subtype hierarchy with payload, per placed tile) both exist in `Maps/TileAttribute.cs`; the enum is not a member of `TileData`.
- **Two direction representations in content.** `Character.Direction` and `Class.SpawnDirection` are `byte` (`Characters/Character.cs:16`, `Classes/Class.cs:15`), whereas `Direction` is an enum used by `Simulation` positions and `MoveIntent`. The byte is cast at the boundary (`src/CryBits.Host/Services/CharacterService.cs:77,202`).
- **`Guid.Empty` is the "none" sentinel** for `Character.ClassId`, `Character.MapId`, `Npc.ShopId`, `Shop.CurrencyId`, and every empty equipment slot; `Item.ReqClassId` instead uses `Guid?` with `null` (`Items/Item.cs:20`). Two encodings of absence coexist.
- **No `settings.json` round-trip.** `Globals.Config` is initialised inline (`Globals.cs:6`) and nothing in `src` assigns `Globals.Config` or references `ServerConfig` outside its own declaration (grep for `ServerConfig` returns only `ServerConfig.cs:7` and `Globals.cs:6`). All configuration behaviour observed is the hard-coded default object.
- **`Map.DefaultLighting` is editor-only.** It is read by `MapProperties` (`src/CryBits.Editors/Forms/Maps/Models/MapProperties.cs:148-149`) but no runtime reader exists; runtime lighting uses `MapChunk.LightingOverride` paths.
- **`MapNpc.Zone` is written but never read.** The editor bounds it with `Globals.MaxZones` (`src/CryBits.Editors/Forms/Maps/Panes/NpcPane.axaml.cs:14`), and no consumer outside `Definitions`/`Editors` reads it.
- **`MapNpc.Spawn` does not mean "enabled".** `true` means "use fixed X/Y"; `false` means "search for any free tile" (`src/CryBits.Simulation/Spawners/NpcSpawner.cs:43-57`).
- **`MapChunk.WithNextVersion()` is unused.** No caller in `src`; chunk versions are assigned at construction (editors pass `1`, e.g. `src/CryBits.Editors/Forms/Maps/Panes/MapCanvasPane.axaml.cs:168`) and by the `-1` eviction sentinel.
- **`MaxWeatherIntensity` is unused.** Declared at `Globals.cs:39`, no reference elsewhere.
- **`Character` duplicates simulation components.** The same data exists as a JSON-persisted `Character` (`Characters/Character.cs`) and as `Position`/`PlayerAppearance`/`LevelComponent`/`AttributesComponent`/`Vitals`/`InventoryState`/`EquipmentState`/`HotbarState` components; the conversion happens in `src/CryBits.Simulation/Spawners/PlayerSpawner.cs` and back out in `src/CryBits.Host/Services/CharacterService.cs:175-228`. The two shapes are maintained independently.
- **`Character.Attributes`/`Vital` arrays are length-implicit.** Lengths are only implied by `Attribute.Count`/`Vital.Count` at each consumer; `Character` itself allows any length (`Characters/Character.cs:12`).
- **`Item.PotionVital` uses the same `Vital` index space as `Class.Vital`/`Npc.Vital`** but is a separate array; a potion that restores HP is `PotionVital[(byte)Vital.Hp]`.
- **`Class.Item` doubles as starting equipment.** Items of `ItemType.Equipment` are placed into `Character.Equipment[item.EquipType]` rather than the inventory (`src/CryBits.Host/Services/CharacterService.cs:92-101`), so `Class.Item` ordering does not equal inventory ordering.
- **Definition ids are generated at construction, not at save.** Every `new Item()` permanently consumes a `Guid`; abandoning an editor draft discards it (`Common/Definition.cs:14`).
- **`Definition` is a `record`, and definitions are copied with `with`** for transport (`ContentSender.cs:16,23`). Because `Chunks` is a reference, `map with { Chunks = [] }` reuses every other reference (including `Npc` list and strings) between the sent copy and the catalog entry.
- **Two storage formats for one model.** Same `Map` type is written as `System.Text.Json` (manifest, chunks omitted) and read/written as `MemoryPack` per chunk; the serializer split is expressed entirely by `[JsonIgnore]` on one property (`Maps/Map.cs:19`).
- **`ChatColors.Green` is `(0,128,0)`, not `(0,255,0)`**, and only White/Red/Green exist; all other chat colours come from `System.Drawing.Color` at the sender (`src/CryBits.Host/Network/Senders/ChatSender.cs:13-33`).

## 12. Open Questions

| Question | File that would answer it |
|---|---|
| Where is `settings.json` read/written? No loader exists for `ServerConfig` anywhere in `src`. | `src/CryBits.Definitions/ServerConfig.cs`, and any configuration bootstrap in `src/CryBits.Server/Program.cs` (none present). |
| Is `Definition.Id` uniqueness enforced for editor-supplied content, or only accidentally by `Dictionary` semantics? | `src/CryBits.Host/Services/ContentService.cs`, `src/CryBits.Editors/Network/PackageSender.cs`. |
| Which subsystem is expected to bump `MapChunk.Version` during editing? Editors construct version `1` and `WithNextVersion()` has no callers. | `src/CryBits.Editors/Forms/Maps/Panes/*`, `src/CryBits.Definitions/Maps/MapChunk.cs`. |
| Is `MapNpc.Zone` intended for spawn zoning, or is it vestigial? `SpawnTile.Zone` is a separate zone channel. | `src/CryBits.Simulation/Spawners/NpcSpawner.cs`, `src/CryBits.Editors/Forms/Maps/Panes/ZonesPane.axaml.cs`. |
| Should `Map.DefaultLighting` feed runtime lighting? It is only read by the editor property grid. | `src/CryBits.Client/Systems/Map/LightningSystem.cs`. |
| Is the `Chunks` dictionary key or the embedded `MapChunk.X/Y` authoritative when they disagree? Save uses the key for the filename; the payload keeps its own coordinates. | `src/CryBits.Persistence/Repositories/MapRepository.cs:73-102`, `src/CryBits.Definitions/Maps/MapChunk.cs:6-14`. |
| Do the `Warp` and `Item` members of the legacy `TileAttribute` enum still mean anything, given that the enum carries no target map/item payload? | `src/CryBits.Definitions/Maps/TileAttribute.cs:35-41`, `src/CryBits.Editors/Graphics/Renderers/TileRenderer.cs:56-71`. |
| Why does `Character` remain outside the `Definition`/MemoryPack model? It is the only content-shaped record without MemoryPack attributes. | `src/CryBits.Definitions/Characters/Character.cs`, `src/CryBits.Persistence/Repositories/CharacterRepository.cs`. |
