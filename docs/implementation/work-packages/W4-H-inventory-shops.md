# W4-H — Inventory, Equipment, Hotbar, and Shops

**Branch:** `feat/w4-h-inventory-shops` · **Worktree:** `.slim/worktrees/w4-h-inventory-shops`

## Scope

- `src/CryBits.Simulation/Systems/Inventory/**`
- `src/CryBits.Simulation/Systems/Equipment/**`
- `src/CryBits.Simulation/Systems/Hotbar/**`
- `src/CryBits.Simulation/Systems/Shops/**`
- `tests/CryBits.Simulation.Tests/Systems/Inventory/**`

W4-G must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## Components/commands used

From `Simulation.Contracts` (W3-A/W3-B):

- `InventoryState`, `EquipmentState`, `HotbarState`, `ShopSession`, `ItemStack`,
  `SlotType`.
- `UseItemCommand`, `EquipCommand`, `UnequipCommand`, `DropItemCommand`,
  `ShopBuyCommand`, `ShopSellCommand`.
- `ItemUsedEvent`, `ItemEquippedEvent`, `ItemUnequippedEvent`,
  `ItemDroppedEvent`, `ShopPurchaseEvent`, `ShopSaleEvent`,
  `CommandRejectedEvent`.
- `ContentSnapshot` definitions: items, shops, classes.

## InventorySystem

Reads: `InventoryState`, `EquipmentState`, `ShopSession`, `Position`.
Writes: `InventoryState`.

- Validate slot bounds, item identity, amount > 0, stackability, and max stack.
- Add/remove/stack atomically; one write scope per mutation; no multi-tick
  settlement.
- Reject mutations while the item is reserved by a trade (W4-J), in a shop
  transaction, or while dead.
- `UseItemCommand`:
  - consumables apply `PotionEffects` and award `PotionExperience`,
  - equipment items route to `EquipmentSystem` (same tick),
  - invalid use -> `CommandRejectedEvent`.
- `DropItemCommand` creates a ground item (W4-I) and removes the stack in the
  same tick; if the ground item cannot be created, the inventory is unchanged.
- No `ItemTakenEvent`/`ItemGivenEvent` feedback loops.

## EquipmentSystem

Reads: `InventoryState`, `EquipmentState`, `PlayerProfile`.
Writes: `InventoryState`, `EquipmentState`, `Vitals`.

- Equip validates slot, class requirement, two-handed conflicts (if modeled),
  and inventory ownership.
- Equip swaps the previous item back into the source inventory slot atomically.
- Unequip moves the item to the first free inventory slot; if none, reject and
  leave both components unchanged.
- Recompute derived max vitals from base stats + equipment modifiers + level.
  If max drops below current, clamp current.
- Emit `ItemEquippedEvent`/`ItemUnequippedEvent` in the same tick.

## HotbarSystem

Reads: `HotbarState`, `InventoryState`, `EquipmentState`.
Writes: `HotbarState`.

- Assign/unassign a hotbar slot from inventory/equipment.
- Use a hotbar slot: resolve the item and route to inventory/equipment use in
  the same tick; no one-tick delay.
- Empty/invalid slot -> `CommandRejectedEvent`.

## ShopSystem

Reads: `ShopSession`, `InventoryState`, `Position`, `NpcState`.
Writes: `InventoryState`, `ShopSession`.

- Opening a shop is an interaction with an NPC whose definition has a shop.
- Buy: validate shop session/open, item is in the shop, currency item and price,
  inventory space/stack limits. Decrement currency and add the item atomically
  in one tick. Emit `ShopPurchaseEvent`.
- Sell: validate item ownership, sell price, inventory change; add currency and
  remove the item atomically. Emit `ShopSaleEvent`.
- No partial transfer on any validation failure. No delayed settlement.
- Shop session is ephemeral; close on disconnect/zone transfer.
- Shop definitions are content; no hardcoded prices.

## Determinism and safety

- No repository/network/rendering access.
- No `Random`; shop prices and item effects are content.
- All mutations through scoped writers.
- Inventory totals are conserved on every rejected operation.
- Reservations from W4-J must be respected once that package lands; leave a
  documented `IIventoryReservationQuery` seam or a comment if W4-J is not merged.

## Tests

- Add/remove/stack/split; max stack boundaries; empty slot selection.
- Use consumable applies effects and XP; use equipment routes to equipment.
- Equip/unequip swaps; no free slot -> rejection; max vitals recompute/clamp.
- Hotbar assign/use; invalid slot rejection.
- Buy/sell success, insufficient currency, full inventory, invalid item,
  closed shop; conservation of items/currency on every failure.
- Dead actor rejection; trade-reserved slot rejection (stub query).
- Same-tick visibility: buy -> inventory delta in the same tick.
- Deterministic event order and counts.
- No delayed `ItemTakenEvent`/`ItemGivenEvent` behavior.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add inventory and equipment systems`
2. `feat(sim): add hotbar and shop systems`
3. `test(sim): add item conservation and shop coverage`

Each body references `Refs: W4-H`.
