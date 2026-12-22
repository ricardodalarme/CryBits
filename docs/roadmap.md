# Roadmap

Status is measured by what a player or game maker can do, not by which code exists.
Last checked against the code on 2026-12-22.

- **Works**: usable from start to finish.
- **Parts**: code and tests exist, but nobody can use it yet.
- **None**: not started.

## For players

| Feature | Status | What is missing |
|---|---|---|
| Log in, create a character, enter the world | Parts | Handshake and spawn are on an unmerged branch |
| See the map | Parts | The client never creates a renderer; the window moves to MonoGame |
| Create an account | None | Only offline mode creates one |
| Create a character | Parts | Client screen only; nothing on the server |
| Walk with prediction | Parts | Steps one tile at a time; changing to free movement |
| See characters animate, with their own look | None | Frames are stored but never played |
| Visual effects and particles | None | |
| Music, light, weather, day and night | Parts | Stored on maps, never used |
| Fight | Parts | NPCs never attack; map PvP rule missing |
| Gain experience and levels | Parts | Kills give no experience; no command to spend points |
| Loot, inventory, equipment | Parts | No command to move items or bind the hotbar |
| Shops | Parts | Nothing opens a shop |
| Warps between maps | Parts | Transfer between zones is not connected |
| Chat, party, trade | Parts | Not reachable from a running client; party and trade chat are rejected |
| Reconnect and keep progress | Parts | Needs the online flow above |
| NPCs with patrols, skills and boss phases | None | Four fixed behaviours |
| Spells, status effects | None | |
| Quests, map events, dialogue | None | |
| Crafting and gathering | None | |
| Guilds, bank, friends, mail, auction house | None | |

## For game makers

| Feature | Status | What is missing |
|---|---|---|
| Edit items, NPCs, classes, shops | Parts | Needs a running content service |
| Edit maps and tilesets | Parts | Same |
| Change a map's music, light and weather | None | Shown as text only |
| Change the game's screens and windows | None | Built-in layout only; moving to Gum |
| Choose the tile size | None | Fixed at 32 pixels |
| Create animations and effects | None | |
| Add a feature without forking | None | Module API |
| Press Play in the editor | None | |
| Let an AI agent build and test the game | None | Editor control works in a prototype |
| Write a small script | None | Compile check works in a prototype |
| Download and run without the .NET SDK | None | |
| Export a game for players | None | |
| Update a game that people already play | None | |
| Template and a finished demo game | None | |
| NuGet packages | None | |

## Order

```mermaid
flowchart LR
    a["1. Stabilise<br/>branch, CI, open lanes"] --> b["2. Playable slice<br/>free movement, two players,<br/>one small world"]
    b --> c["3. Modules<br/>port existing features"]
    c --> d["4. RPG depth<br/>spells, effects, events, quests"]
    d --> e["5. For everyone<br/>scripts, download, template, guides"]
    e --> f["6. Delete legacy"]
```

**The slice is done when** two people on two computers sign up, create characters, see
each other walk freely with animations, fight an NPC, gain experience, pick up loot,
visit a shop, change maps, log out, return and find everything as they left it.

**Modules are done when** spells exist as a module and adding them changed no engine
file.

No new feature area starts before the slice is done.
