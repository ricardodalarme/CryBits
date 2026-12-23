# Roadmap

What a player or game maker can do decides the status, not which code exists. The full list
is in [Features](features.md). Last checked against the code on 2026-12-23.

## What works today

- **Play:** play alone in one command or online with another player: sign up, create a
  character, walk freely, fight, gain levels, loot, equip, shop, talk, follow quests, chat, join
  a party, trade and change maps. The whole slice is proved from sign-up to a server restart,
  including a lossy delayed link.
- **Make:** edit maps with autotiles, items, NPCs, classes, shops, dialogue, quests, rules and
  languages, and press Play. Change the game's windows with Gum; the interface is compiled
  into the bundle and checked for missing images, fonts and broken files.
- **Extend:** add commands, components, effects and content with a C# module.
- **Run:** one zone per map that restarts after a fault, safe trades and saves, staff commands,
  health and measurements. Single-player runs the real server program with a local SQLite file.
- **Agents:** make, play and check a game through `crybits mcp`.

## What stops a public game today

- A player cannot type a server's fingerprint on the login screen; they start the client with `--pin`.
- Players can attack each other everywhere.
- Anyone can take loot from the ground.
- There is no backup command and no item history.
- Crowds are too slow: see the table in [Server](architecture/server.md).

## Order

```mermaid
flowchart LR
    m3["M3 Playable slice"] --> m4["M4 Modules"] --> m5["M5 Safe online"]
    m5 --> m6["M6 Any RPG"]
    m6 --> m7["M7 Living world"] --> m8["M8 Community"]
    m6 --> m9["M9 For game makers"]
    m8 --> m10["M10 Demo and 1.0"]
    m9 --> m10
```

| Milestone | Done when |
|---|---|
| M3 Playable slice | Two people on two computers meet, fight, trade, log out and return |
| M4 Modules | Adding a feature changes no engine file |
| M5 Safe online | A small public server runs encrypted, backed up and fair |
| M6 Any RPG | A maker builds own stats, items, spells, events and quests without code |
| M7 Living world | A town lives by the clock and a party beats a boss in its own dungeon |
| M8 Community | Guilds, a market and staff tools keep a game running for months |
| M9 For game makers | Someone without .NET makes, tests and gives away a game |
| M10 Demo and 1.0 | New players finish the demo without a blocking problem |

In M6, custom stats and items with their own data come first, because they change saved data.
