# Milestones

`work.py ready` knows the dependencies. This page says what to prefer when several tickets
are ready.

| # | Milestone | Main epics | Done when |
|---|---|---|---|
| 1 | Stable base | E01, E09-03 | Open lanes are merged, gates pass twice in a row, budgets are measured |
| 2 | Risky ideas proven | E03-01, E04-01, E05-01, E05-02, E14-01, E17-01 | Each has a working test and its ADR still holds |
| 3 | Playable slice | E02, E13, E14, E15-01, E15-02, E16-01, E16-02 | E02-11 passes: two people sign up, meet, fight, loot, shop, warp, return |
| 4 | Modules | E03, E06 | Existing features are modules and QUIC is gone |
| 5 | Safe online | E05, E09, E20-04, E21-04, E21-06, E30-04, E31-01 | A small public server runs encrypted, backed up and fair |
| 6 | Any RPG | E19, E20, E21, E22, E24, E25, E27-01 to 03, E12-01 to 03 | Stats, items, spells, events and quests are made in the editor without code |
| 7 | Living world | E23, E26, E27, E28, E09-04 | A town lives by the clock; a party beats a boss in its own dungeon |
| 8 | Community | E21, E29, E30, E31 | Guilds, a market and staff tools work |
| 9 | For game makers | E11, E12, E32, E33, E16-04, E17 | Someone without the .NET SDK makes and exports a game |
| 10 | Demo and 1.0 | E18 | Two new players finish thirty minutes without a blocking problem |

Each ticket has a `milestone` field (`M5`). `.work/milestones.md` explains the order, and
`.work/feature-standard.md` lists what every feature must include. Milestone 9 may start next
to 7 and 8.

Rules of preference:

1. Nothing from milestones 5 to 10 starts before milestone 3 is done, except work on
   independent files that would otherwise leave an agent idle.
2. Risk first. If an ADR could be wrong, find out in milestone 2.
3. Use the engine's own tools as soon as they exist. After E17-04, play through the MCP
   server at every milestone.
4. The legacy engine is deleted (ADR-012). Do not bring its code back.
