# Milestones

`work.py ready` knows the dependencies. This page says what to prefer when several tickets
are ready.

| # | Milestone | Main epics | Done when |
|---|---|---|---|
| 1 | Stable base | E01, E09-03 | Open lanes are merged, gates pass twice in a row, budgets are measured |
| 2 | Risky ideas proven | E03-01, E04-01, E05-01, E05-02, E14-01, E17-01 | Each has a working test and its ADR still holds |
| 3 | Playable slice | E02, E13, E14, E15-01, E15-02, E16-01, E16-02 | E02-11 passes: two people sign up, meet, fight, loot, shop, warp, return |
| 4 | Modules | E03, E06, E05 | Existing features are modules and QUIC is gone |
| 5 | RPG depth | E07, E15, E08-03, E08-07, E08-08 | Spells, effects, events, dialogue and quests can be made in the editor |
| 6 | For everyone | E08, E11, E12, E16, E17 | Someone without the .NET SDK makes and exports a game |
| 7 | Demo game | E18 | Two new players finish thirty minutes without a blocking problem |
| 8 | Clean up | E10 | 16 projects ([ADR-068](../../../../docs/decisions/0068-from-37-projects-to-about-17.md)) |

Rules of preference:

1. Nothing from milestones 5 to 8 starts before milestone 3 is done, except work on
   independent files that would otherwise leave an agent idle.
2. Risk first. If an ADR could be wrong, find out in milestone 2.
3. Use the engine's own tools as soon as they exist. After E17-04, play through the MCP
   server at every milestone.
4. The legacy engine is deleted (ADR-012). Do not bring its code back.
