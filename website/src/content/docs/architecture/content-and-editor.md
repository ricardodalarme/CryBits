---
title: "Content and editor"
---

## A game is a folder

```text
MyGame/
  rules.json                stats, vitals, start map and other rules
  definitions/              one folder per kind: items/consumables.json, npcs/bat.json, ...
  maps/                     one folder per map
  localization/             en.json, pt-BR.json
  assets.json, assets/      tilesets, sprites, audio, fonts
  ui/                       Gum project: screens, windows and their images
  modules/                  only for games with modules
  scripts/                  optional C# scripts (not run yet)
```

Small files keep Git diffs readable. Entries carry a stable id, so renaming a file does not
break references.

## The record is the format

A definition file lies in the folder of its kind, which has the name of the list
(`definitions/items/`, `definitions/npcs/`), and is `{ "items": [ ... ] }`. It holds one entry
or several and its name is free; the editor names a new one by its id. Each entry is the C# record
itself: the same names in camel case, ids as GUIDs, colours as `"#RRGGBB"`, flags as a list of names.
A field at its default is not written, and an unknown field is an error that names it. Bundles hold
the same JSON. So a new field is added to the record only; `ContentJson` reads and writes it. The
game rules are a record too: `rules.json` is `GameRules` plus the fallback locale. A map file is its
`MapDefinition` record plus its painted chunks, one line of text per tile row; a bundle holds the
same record JSON, and only the tile chunks are binary.

A map lists its own tile layers, each `ground` (below characters) or `fringe` (above them), and a
chunk keys its tiles by layer id; collision and attributes belong to the chunk
([ADR-094](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0094-maps-have-their-own-list-of-tile-layers.md)).

`ContentType`, made from `[Definition]`, is the one description of a content type, built-in or
from a module. One walk, `ContentWalk`, finds every reference, asset and text key in any
definition or map; validation, find-uses, asset usage and translation checks all use it.

A new built-in type is its record and one line in `ContentType.BuiltIn`, plus its own rules if it
has any. It gets its files, bundle list, editor tab, generated form, agent tools and identity
checks from that. A typed property on `DefinitionSet` is optional; `Get<T>()` works without it.

## From folder to game

```mermaid
flowchart LR
    files["JSON and assets"] --> load["Load"] --> check["Validate<br/>references, ranges, maps"]
    check -->|problems| report["Error with file,<br/>line and fix"]
    check --> pack["Pack<br/>atlases, chunks"]
    pack --> bundle[("Immutable bundle<br/>named by hash")]
    bundle --> server["Server"] -->|missing files only| client["Client cache"]
```

The same compiler runs in the editor, the dev server, the command line and CI, so a
game that builds in one builds in all. A bundle has a server part and a client part.
Loot chances and event conditions stay in the server part.

## Editor

```mermaid
flowchart TB
    shell["Editor window"] --> maps["Maps"]
    shell --> defs["Definitions<br/>items, NPCs, spells, quests"]
    shell --> events["Events and dialogue"]
    shell --> look["Animations<br/>and effects"]
    shell --> assets["Assets and text"]
    shell --> problems["Problems"]
    shell -->|Edit interface| gum["Gum tool"] --> disk
    maps & defs & events & look & assets --> doc["Project documents<br/>undo, redo, dirty state"]
    doc <--> disk[("Game folder")]
    shell --> play["Play"] --> dev["Dev server and client"]
```

- **Definition forms are generated** from the definition type: number boxes, reference
  pickers, lists, effect pickers. A module gets an editor for free and can replace the
  form when it wants something better.
- **Properties** shows a property grid for the map or for what is selected: name, music, light,
  weather, fog, spawns and warps. Every change can be undone
  ([ADR-085](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0085-the-editor-uses-nox.md)).
- **Panels** can be moved, floated and closed. The editor remembers the layout.
- **Maps** are painted with tiles, autotiles, areas, spawns, warps and events.
- **Layers** of a map are added, named, ordered, switched between ground and fringe, hidden and
  deleted in their own pane.
- **Tiles** have a collision shape: whole, part or one side. Objects can be placed anywhere,
  with snapping to the grid.
- **Animations** cuts a sheet into frames, names them and previews all layers together.
- **Effects** edits a timeline and plays it on a test character.
- **Edit interface** opens the Gum tool on the game's `ui/` folder. Gum is a separate
  program and comes with the download. See [the client page](/architecture/client/#game-interface).
- **Problems** updates while you type and jumps to the source.
- **Play** starts a server and a client on the current folder.

The editor and the agent tools change content only through `ProjectSession`, in
`CryBits.Content.Pipeline`. It opens a game folder, applies edits, undoes and redoes them, checks
the draft and saves it. Saving keeps the history.

## Live reload

```mermaid
sequenceDiagram
    participant E as Editor
    participant S as Dev server
    participant C as Client
    E->>S: files changed
    S->>S: compile and validate in background
    alt invalid
        S-->>E: problems, old content keeps running
    else valid
        S->>S: swap at a tick boundary
        S-->>C: disconnect
        C->>S: join again
    end
```

The server changes its content only between ticks, so one tick reads one revision. Clients learn
content when they join, so the change ends every session and players log in again.

Production uses the same swap, but only when an operator asks for it. A revision that
removes something players still own is refused with a list of what uses it.

## Updating a live game

Players get new content when they connect, and the game program updates itself. A character
document and each of its module sections have a version; upgrading old versions is not built,
because nothing has been released. Removing an item asks for a replacement.
See [ADR-083](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0083-live-games-can-be-updated.md).

## Creating content

People create content in our editor: maps, tilesets, autotiles, definitions, localization
and rules. There are no importers from other editors. Assets are our own PNG image and
sound file intake and stay in the game folder.

## Download and export

The download contains the editor, the Gum tool, the server and the client, and needs nothing else
installed. **Export** produces a server package and a player package with the game's name,
icon and content. Scripts are included compiled. Games with modules are exported from their
own project.

## Working in a team

Use Git branches and pull requests. There is no content service.

The engine ships as binaries. A game folder and its assets belong to the person making
the game; this repository only carries a small demo.
