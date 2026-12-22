---
name: crybits-engine
description: The authoritative target-architecture skill for the CryBits engine rewrite. Load before designing or implementing any src/CryBits.* project. Covers project layers, dependency boundaries, ECS and determinism rules, protocol, server, client, persistence, content, editors, and the non-negotiable invariants.
license: MIT
---

# CryBits Target Engine

`AGENTS.md` is binding. The design is in `docs/architecture/`. Read the overview, then
the page for your area. This skill does not repeat them.

| Working on | Read |
|---|---|
| New feature, registration | `docs/architecture/modules.md` |
| Items, spells, events, quests | `docs/architecture/gameplay.md` |
| ECS, tick, zones, saves | `docs/architecture/server.md` |
| Transport, snapshots, messages | `docs/architecture/networking.md` |
| Rendering, HUD, input | `docs/architecture/client.md` |
| Compiler, project folder, editor | `docs/architecture/content-and-editor.md` |
| Why it is like this | `docs/decisions/README.md` |

## The code is behind the design

These exist in code but are being replaced. Do not extend them:

| In the code | Replaced by | Epic |
|---|---|---|
| `System.Net.Quic` transport | LiteNetLib plus encryption | E05 |
| `.cbs` files, `Protocol.Schema` | C# attributes and one generator | E06 |
| Fixed system and component lists | Module registration | E03 |
| Content service as a requirement | Local project folder | E08 |

ADRs marked proposed need the maintainer's approval first.

## Before you finish

- Could a game maker do the same thing from outside the engine? If not, why?
- Can a player or game maker reach the feature from a running program?
- Is it integer-only, deterministic and written through the ECS write API?
- Does any network callback do more than enqueue?
- Does `./eng/gates.sh` pass?
