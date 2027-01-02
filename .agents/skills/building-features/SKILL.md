---
name: building-features
description: Adds RPG features through the CryBits module API and shared vocabulary of conditions, effects, targeting, events and scripts. Use when building items, spells, status effects, quests, dialogue, map events, loot, crafting, guilds, a module, or the script API.
---

# Building features

Read `website/src/content/docs/architecture/modules.md` and `website/src/content/docs/architecture/gameplay.md`. Names there are the
target: check what E03 has built before using them.

## Decide first

- **Can existing parts express it?** A potion, a trap and a poisoned sword are effects and
  conditions. Compose before you create.
- **Is it one game's rule or every game's?** One game: content, script or that game's module.
  Every game: a built-in module.
- **Could a game maker have built it from outside?** Built-in features get no private route. If
  one is needed, improve the public API and say so in the report.

## A complete feature has

The full standard is `.work/feature-standard.md`. In code that means:

- [ ] A definition, with validation that names the file and how to fix it
- [ ] Components, commands and events registered by the module
- [ ] A system in the server part, and nothing from it in the client part
- [ ] A save section with a version, if it must survive logout
- [ ] Values and actions for the interface, plus sounds and visual effects
- [ ] A usable editor form, without custom code where possible
- [ ] Text in English and Portuguese
- [ ] An example in `samples/StarterGame`
- [ ] Tests for the rule, for cheating, and for disconnecting halfway
- [ ] Tools in `crybits mcp`, so agents can make and play it

Skip a line only when it does not apply, and say so in the report.

## Rules

- Names are `module.thing`, lowercase. `rpg.` and `crybits.` are reserved.
- Modules meet through components and events, not by calling each other's systems.
- Effects and conditions are open: register them. Never add an enum value and a `switch`.
- Items, gold and rewards change in one step. A disconnect gives all or nothing, once.
- Running events are saved positions, not threads, and have a budget per tick.
- Loot chances and hidden conditions stay in the server part of the bundle.
- Scripts use only the approved API. The check prevents mistakes, not attacks
  ([ADR-074](../../../docs/decisions/0074-three-levels-events-c-scripts-and-modules.md)).
