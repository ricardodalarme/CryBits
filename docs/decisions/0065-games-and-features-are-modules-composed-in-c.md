# ADR-065: Games and features are modules composed in C#

**Status:** accepted · 2026-12-22

Every gameplay feature, including the built-in RPG features, is a module
registered through one public builder. The engine has no private route.

**Why.** Adding one component today means editing the ID table, the schema
catalog, the structural remover table, a 921-line snapshot codec, three system
layouts and five test kits. Users would have to fork the engine.

**Consequences.**
- A feature has a shared part (definitions, components, commands, events), a
  server part (systems) and a client part (HUD, input, presentation). The client
  never references server code.
- Built-in modules use only public API, enforced by an architecture test. If the
  spells module needs an engine change, the module API is wrong.
- Registration order never affects results. Systems declare order, and the
  existing graph validates it.
