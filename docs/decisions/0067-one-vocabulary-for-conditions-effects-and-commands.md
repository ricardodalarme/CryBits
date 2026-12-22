# ADR-067: One vocabulary for conditions, effects and commands

**Status:** accepted · 2026-12-22

**Replaces:** ADR-047 once status effects land

Items, spells, status effects, quests, dialogue and map events share the same
building blocks: conditions, effects, targeting and event commands.

**Why.** These are the same ideas in every RPG editor. Building them per feature
means five implementations and five editors.

**Consequences.**
- The sets are open. C# 15 `closed` hierarchies and `union` types restrict cases
  to one assembly or one declaration, so they cannot be the extension point. Use
  them for closed engine results, not for effects.
- Each kind is a record with a string discriminator plus one registered handler.
- Everything runs on the server and is integer-only and deterministic.
