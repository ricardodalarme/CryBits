# ADR-073: One map instance is one zone

**Status:** proposed · 2026-12-22

The server creates one zone per running map instance. Zones are started from
content rather than from GUIDs in configuration.

**Why.** Today zones are configured by hand, and a map whose zone is not listed
spawns nothing. One rule covers the open world, dungeons and private instances.

**Consequences.** Warping always moves a character between zones, so that path
must be solid. Empty instances stop ticking. Zones share no mutable state, which
allows ticking them in parallel later.
