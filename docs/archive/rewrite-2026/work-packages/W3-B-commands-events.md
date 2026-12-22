# W3-B — Commands, Events, and Core Snapshots

**Branch:** `feat/w3-b-commands-events` · **Worktree:** `.slim/worktrees/w3-b-commands-events`

## Scope

- `src/CryBits.Simulation.Contracts/Commands/**`
- `src/CryBits.Simulation.Contracts/Events/**`
- `src/CryBits.Simulation.Contracts/Snapshots/**`
- `tests/CryBits.Simulation.Tests/Commands/**`
- `tests/CryBits.Simulation.Tests/Events/**`
- `tests/CryBits.Simulation.Tests/Snapshots/**`

W3-A must be merged first. Do not edit components, solution, props, packages,
docs, or other projects.

## Commands

Commands are immutable `readonly record struct`s. Every command carries the
acting `EntityHandle Actor` and a monotonic client `uint Sequence`. Commands are
requests and can be rejected.

Enums:

- `MovementMode` (from W3-A)
- `ChatChannel`: `Local`, `Global`, `Party`, `Trade`, `Private`, `System`
- `CommandRejectionReason`: `InvalidState`, `OutOfRange`, `NotVisible`,
  `OutOfRangeTarget`, `OnCooldown`, `NotEnoughCurrency`, `InventoryFull`,
  `ReservationConflict`, `RateLimited`, `Unauthorized`, `UnknownTarget`,
  `InvalidSequence`, `InvalidMessage` (append-only; blank chat text).

Commands:

- `MoveCommand(Actor, Sequence, Direction, MovementMode)`
- `AttackCommand(Actor, Sequence, EntityHandle Target)`
- `UseItemCommand(Actor, Sequence, int InventorySlot)`
- `UseHotbarCommand(Actor, Sequence, int HotbarSlot)`
- `EquipCommand(Actor, Sequence, int InventorySlot)`
- `UnequipCommand(Actor, Sequence, EquipmentSlot Slot)`
- `DropItemCommand(Actor, Sequence, int InventorySlot, int Amount)`
- `PickupItemCommand(Actor, Sequence, EntityHandle GroundItem)`
- `ShopBuyCommand(Actor, Sequence, ContentId<ShopDefinition> Shop,
  ContentId<ItemDefinition> Item, int Amount)`
- `ShopSellCommand(Actor, Sequence, ContentId<ShopDefinition> Shop,
  ContentId<ItemDefinition> Item, int Amount)`
- `ChatCommand(Actor, Sequence, ChatChannel, FixedString256 Message,
  FixedString64 TargetName)`
- `WarpCommand(Actor, Sequence, MapId Map, TilePosition Position)`
- `PartyInviteCommand(Actor, Sequence, EntityHandle Target)`
- `PartyAcceptCommand(Actor, Sequence, EntityHandle Leader)`
- `PartyLeaveCommand(Actor, Sequence)`
- `TradeInviteCommand(Actor, Sequence, EntityHandle Target)`
- `TradeOfferCommand(Actor, Sequence, EntityHandle Target, int InventorySlot,
  int Amount)`
- `TradeConfirmCommand(Actor, Sequence, EntityHandle Target)`
- `TradeCancelCommand(Actor, Sequence, EntityHandle Target)`

All commands validate value ranges in constructors where practical. `Sequence`
must be non-zero; zero is reserved for internal/system commands.

Invalid client values throw `CommandValidationException(Reason, Message)`.
Ingress catches it and emits `CommandRejectedEvent` with `ex.Reason`; it never
tears down the session or aborts the tick. The boundary reasons are
`InvalidSequence` (zero sequence), `OutOfRange` (absent identity, slot, amount,
undefined enum, non-cardinal, empty identity), and `InvalidMessage` (blank
chat). Gameplay verdicts use the remaining reasons. `ChatChannel.System` is
constructible but client-unauthorized at gameplay. Chat is capped at 256
UTF-8 bytes. `CommandRejectedEvent` may carry sequence 0 / an absent actor when
the original message never had a usable identity.

## Events

Events are immutable facts, never requests. Every event carries the tick at which
it occurred.

- `EntitySpawnedEvent(EntityHandle Entity, EntityKey Key, EntityKind Kind, Tick Tick)`
- `EntityDespawnedEvent(EntityHandle Entity, Tick Tick)`
- `EntityMovedEvent(EntityHandle Entity, TilePosition From, TilePosition To,
  WorldPosition World, Direction Facing, Tick Tick)`
- `EntityWarpedEvent(EntityHandle Entity, MapId FromMap, MapId ToMap,
  TilePosition Position, Tick Tick)`
- `DamageDealtEvent(EntityHandle Attacker, EntityHandle Victim, int Amount,
  bool Critical, Tick Tick)`
- `EntityDiedEvent(EntityHandle Entity, EntityHandle? Killer, Tick Tick)`
- `EntityRespawnedEvent(EntityHandle Entity, TilePosition Position, Tick Tick)`
- `ExperienceAwardedEvent(EntityHandle Entity, long Amount, Tick Tick)`
- `LevelUpEvent(EntityHandle Entity, int NewLevel, Tick Tick)`
- `CommandRejectedEvent(EntityHandle Actor, uint Sequence,
  CommandRejectionReason Reason, Tick Tick)`
- `ChatMessageEvent(EntityHandle Sender, ChatChannel Channel,
  FixedString256 Message, Tick Tick)`
- `ItemUsedEvent(EntityHandle Entity, int Slot, Tick Tick)`
- `ItemEquippedEvent(EntityHandle Entity, EquipmentSlot Slot, Tick Tick)`
- `ItemUnequippedEvent(EntityHandle Entity, EquipmentSlot Slot, Tick Tick)`
- `ItemPickedUpEvent(EntityHandle Entity, EntityHandle GroundItem, Tick Tick)`
- `ItemDroppedEvent(EntityHandle Entity, EntityHandle GroundItem, Tick Tick)`
- `ShopPurchaseEvent(EntityHandle Entity, ContentId<ItemDefinition> Item,
  int Amount, int TotalPrice, Tick Tick)`
- `ShopSaleEvent(EntityHandle Entity, ContentId<ItemDefinition> Item,
  int Amount, int TotalPrice, Tick Tick)`
- `PartyChangedEvent(EntityHandle Entity, PartyChangeKind Kind, Tick Tick)`
- `TradeCommittedEvent(EntityHandle A, EntityHandle B, Tick Tick)`

`EntityKind`: `Player`, `Npc`, `GroundItem`, `Effect`.
`PartyChangeKind`: `Invited`, `Joined`, `Left`, `Kicked`, `LeaderChanged`, `Disbanded`.

## Snapshots (contracts only)

Protocol generation lands in W5. Define the stable snapshot contract shapes now:

- `SnapshotHeader(ulong ServerTick, uint SnapshotSequence, uint BaselineSequence,
  uint AckInputSequence, ZoneId Zone, SnapshotFlags Flags)`.
- `SnapshotFlags` `[Flags]`: `Keyframe`, `Fragment`, `HasSocial`.
- `EntitySpawnSnapshot(WireEntityId Id, EntityKey Key, EntityKind Kind)`.
- `EntityDespawnSnapshot(WireEntityId Id)`.
- `PositionSnapshot(TilePosition Tile, WorldPosition World, Direction Facing)`.
- `VitalsSnapshot(int Hp, int Mp, int MaxHp, int MaxMp)`.
- `MovementSnapshot(WorldPosition Target, Direction Direction,
  MovementMode Mode, bool Moving)`.
- `SnapshotFragment(uint SnapshotSequence, byte FragmentIndex,
  byte FragmentCount, ReadOnlyMemory<byte> Payload)`.
- `KeyframeRequest(ZoneId Zone, uint LastSnapshotSequence)`.
- `KeyframeResponse(ZoneId Zone, uint SnapshotSequence, ReadOnlyMemory<byte> Payload)`.

No serializers here. No MemoryPack, no attributes.

## Tests

- Command sequence zero rejected; range validation.
- Events preserve tick and entity identity.
- Snapshot header flags and fragment validation.
- No command/event type contains mutable state or managed collections.
- Equality of records with `FixedString256`.

## Acceptance

```bash
dotnet build src/CryBits.Simulation.Contracts/CryBits.Simulation.Contracts.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add client command contracts`
2. `feat(sim): add simulation event contracts`
3. `feat(sim): add snapshot contract shapes`

Each body references `Refs: W3-B`.
