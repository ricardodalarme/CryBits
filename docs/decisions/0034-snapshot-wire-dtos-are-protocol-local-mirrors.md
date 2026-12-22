# ADR-034: Snapshot wire DTOs are protocol-local mirrors

**Status:** accepted · 2026-10-23

> Superseded by ADR-066. Still describes the code until the matching ticket lands.

`CryBits.Protocol` must not reference `Simulation.Contracts`, so snapshot DTOs,
`EntityKind`, and `SnapshotComponentId` are hand-maintained mirrors. W7-F owns
the mapping and the component-body codec. Numeric values are pinned by tests;
a change to either side must update the mirror deliberately. Component bodies
and inventory changed-field masks are W5-D-opaque and owned by W7-F/W4-H.
