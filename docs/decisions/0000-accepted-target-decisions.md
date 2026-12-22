# ADR-000: Accepted target decisions

The target specification in [`target-architecture.md`](../archive/rewrite-2026/target-architecture.md)
is the design authority. This file records delivery decisions and the
implementation-level interpretations needed to execute it.

## Accepted target decisions

D1–D20 from the target specification are accepted as written. In particular:

- no server ECS on the client;
- simulation does not depend on the wire format;
- server-authoritative movement with prediction and replay;
- party and trade are simulation domain aggregates;
- `EntityKey` / `EntityHandle` / `WireEntityId` identity triad;
- 30 Hz fixed authoritative tick;
- zone-partitioned world;
- staged, immutable, revisioned content;
- Avalonia for all UI, MonoGame for the game viewport (the game's own interface now uses
  Gum, see ADR-077);
- typed options instead of static globals;
- integer-only deterministic simulation;
- named deterministic RNG streams;
- custom sparse-set ECS;
- QUIC transport plus loopback (replaced by ADR-063: UDP through LiteNetLib);
- schema-first generated serialization;
- EF Core + PostgreSQL/SQLite;
- stable `ContentId`/`AssetId`;
- Roslyn incremental generation;
- no product `InternalsVisibleTo`;
- deterministic verification as production infrastructure.
