# ADR-070: Stats, equipment slots and item categories are data

**Status:** proposed · 2026-12-22

A game defines its own stats, vitals, equipment slots, item categories and
damage types as content.

**Why.** `StatBlock` fixes Strength, Endurance, Intelligence, Agility and Will, and
`EquipmentSlot` and `ItemKind` are enums. A sci-fi game, or one with rings, would
need an engine fork.

**Consequences.** Components stay unmanaged by using fixed-capacity inline arrays
indexed by a catalog index. Limits are explicit (proposed: 32 stats, 16 slots)
and checked by content validation. Saves store names, not indexes.
