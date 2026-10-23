# W3-A — Simulation Component Contracts

**Branch:** `feat/w3-a-simulation-contracts` · **Worktree:** `.slim/worktrees/w3-a-simulation-contracts`

## Scope

Create `CryBits.Simulation.Contracts` (references `CryBits.Core`,
`CryBits.Content`) and its tests:

- `src/CryBits.Simulation.Contracts/Components/**`
- `tests/CryBits.Simulation.Tests/Components/**`

Do not edit the solution, props, packages, docs, or other projects. The
orchestrator creates the project skeleton and solution entry.

## Component identity

`ComponentId` is a stable `ushort` namespace. IDs are never reused.

```csharp
public static class ComponentId
{
    public const ushort Position = 1;
    public const ushort Movement = 2;
    public const ushort Vitals = 3;
    public const ushort Appearance = 4;
    public const ushort PlayerProfile = 5;
    public const ushort NpcState = 6;
    public const ushort PathFollow = 7;
    public const ushort Aggro = 8;
    public const ushort Combat = 9;
    public const ushort Progression = 10;
    public const ushort Spawn = 11;
    public const ushort ZoneTransfer = 12;
    public const ushort Inventory = 13;
    public const ushort Equipment = 14;
    public const ushort Hotbar = 15;
    public const ushort ShopSession = 16;
}
```

`ComponentFlags` `[Flags]`: `None`, `Replicated`, `ServerOnly`, `Persistent`.

`ComponentSchema(ushort Id, string Name, int Size, ComponentFlags Flags)`.

`ComponentSchemaCatalog`: static immutable array of schemas, `Get`, `TryGet`,
`All`, and `Validate()` that asserts unique IDs, non-empty names, positive
sizes, and that the registered size equals `Unsafe.SizeOf<T>()` for each
component (use a small generic registration helper).

## Components

All components are `readonly struct`, `unmanaged`, and contain no managed
references (no `string`, `List<T>`, arrays, or class fields). Use
`[InlineArray]` or bit-packing for bounded collections.

- `MovementMode`: `Walk`, `Run`.
- `Position(MapId Map, TilePosition Tile, WorldPosition World, Direction Facing)`.
- `Movement(WorldPosition Target, TilePosition Destination, Direction Direction,
  MovementMode Mode, int SpeedUnitsPerTick, bool Moving)`.
- `Vitals(int Hp, int Mp, int MaxHp, int MaxMp)`.
- `Appearance(AssetId Sprite, int Palette, byte Gender, byte Hair, byte Body)`.
- `PlayerProfile(FixedString64 Name, ContentId<ClassDefinition> Class,
  byte AccessLevel)`.
- `NpcState(ContentId<NpcDefinition> Definition, EntityHandle Target,
  int SpawnIndex, long RespawnTick)`.
- `PathFollow(ulong Steps0, ulong Steps1, byte Length, byte Index)`:
  - packs up to 64 `Direction` values, two bits each.
  - `GetStep(int)`, `WithPath(ReadOnlySpan<Direction>)`, `Remaining`,
    `Advance()`, `IsComplete`.
  - directions are stored in traversal order.
- `Aggro(EntityHandle Target, int Threat, long LastUpdatedTick)`.
- `Combat(EntityHandle Target, long LastAttackTick, int CooldownTicks)`.
- `Progression(long Experience, int Level, int StatPoints, int Strength,
  int Endurance, int Intelligence, int Agility, int Will)`.
- `Spawn(ContentId<NpcDefinition> Definition, TilePosition SpawnTile,
  int RespawnSeconds, long RespawnAtTick)`.
- `ZoneTransfer(ZoneId TargetZone, MapId TargetMap, TilePosition TargetPosition,
  TransferState State)`. `TransferState`: `Requested`, `Ready`, `Committed`.
- `SlotType`: `Inventory`, `Equipment`, `Hotbar`.
- `ItemStack(ContentId<ItemDefinition> Item, int Amount)` with `Empty` and
  `IsEmpty`.
- `InventoryState` — up to 30 `ItemStack` slots in `[InlineArray(30)]`.
  `GetSlot(int)`, `WithSlot(int, ItemStack)`, `WithAmount(int, int)`,
  `ClearSlot(int)`, `ReadOnlySpan<ItemStack> Slots`. Immutable value semantics.
- `EquipmentState` — one `ItemStack` per `EquipmentSlot` in
  `[InlineArray(6)]`. `Get(EquipmentSlot)`, `With(EquipmentSlot, ItemStack)`,
  `ReadOnlySpan<ItemStack> Slots`.
- `HotbarState` — 10 `HotbarSlot(ContentId<ItemDefinition> Item, SlotType Type)`
  entries in `[InlineArray(10)]`. `Get(int)`, `With(int, HotbarSlot)`.
- `ShopSession(ContentId<ShopDefinition> Shop, bool Open)`.

Each component has a schema registration with the correct stable ID, flags,
and size. Position/Movement/Vitals/Appearance/PlayerProfile/NpcState/PathFollow/
Aggro/Combat/Progression/Spawn/ZoneTransfer/Inventory/Equipment/Hotbar/
ShopSession are registered. `PathFollow` and `Aggro` are `ServerOnly`;
inventory/equipment/hotbar are replicated and persistent; `ShopSession` is
replicated and ephemeral.

## Tests

- All components are `unmanaged`: add `where T : unmanaged` assertions using a
  generic test method over every component type.
- Schema IDs match the constants; no duplicate IDs; sizes match
  `Unsafe.SizeOf<T>()`.
- `PathFollow` packs/unpacks 0, 1, 32, 63, and 64 directions correctly; invalid
  length rejected; `Advance` and `Remaining` behave.
- Inventory/equipment/hotbar slot access, immutability, bounds rejection, and
  `ItemStack.Empty` semantics.
- All new components are `unmanaged` and their schema sizes match
  `Unsafe.SizeOf<T>()`.
- Default values are safe (no null references, no invalid enum crashes).
- `PlayerProfile` uses `FixedString64` and can round-trip a name.

## Acceptance

```bash
dotnet build src/CryBits.Simulation.Contracts/CryBits.Simulation.Contracts.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add component identity and schema catalog`
2. `feat(sim): add core simulation components`

Each body references `Refs: W3-A`.
