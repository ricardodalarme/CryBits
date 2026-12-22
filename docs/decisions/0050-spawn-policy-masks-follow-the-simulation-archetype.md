# ADR-050: Spawn-policy masks follow the simulation archetype

**Status:** accepted · 2026-10-24

`SnapshotSpawnPolicy` required `Appearance` for every kind, which no simulation
system produces for NPCs or ground items. The masks are:

| Kind | Required components |
|---|---|
| Player | `Position`, `Movement`, `Vitals`, `Appearance`, `PlayerProfile` |
| Npc | `Position`, `Movement`, `Vitals`, `NpcState` |
| GroundItem | `Position`, `GroundItem` |
| Effect | `Position`, `Appearance` |

`Appearance` for NPCs and ground items is a **replication projection**
obligation: W7-D/W7-F synthesize it from `NpcDefinition.Sprite` /
`ItemDefinition.Icon` (or omit it) when encoding a spawn; the simulation
archetype does not carry it. Components are add-only; the mask never shrinks.
