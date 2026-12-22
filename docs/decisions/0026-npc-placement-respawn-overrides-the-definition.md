# ADR-026: NPC placement respawn overrides the definition

**Status:** accepted · 2026-10-23

`NpcPlacement.RespawnSeconds >= 0` overrides `NpcDefinition.RespawnSeconds`;
`-1` inherits the definition. Placements are authored per map and must be able
to tune a single spawn without forking the NPC definition.
