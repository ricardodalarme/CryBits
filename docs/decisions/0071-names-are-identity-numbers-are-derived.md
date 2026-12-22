# ADR-071: Names are identity, numbers are derived

**Status:** proposed · 2026-12-22

**Replaces:** ADR-048 and the append-only ID rules

Components, messages and definitions are identified by a namespaced string such
as `rpg.vitals`. Compact wire numbers come from sorting the names at startup. A
contract hash in the handshake proves both sides agree.

**Why.** Hand-assigned numbers collide as soon as two people write modules. Client
and server ship from the same game build, so numbers need no meaning beyond one
connection.

**Consequences.** Different builds cannot talk to each other and get a clear
"update required". Anything on disk uses names. Renaming a saved component needs
an alias or a migration.
