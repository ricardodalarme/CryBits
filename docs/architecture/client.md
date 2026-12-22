# Client

```mermaid
flowchart TB
    net["Network thread"] -->|snapshots, events| replica["Replica world<br/>what the player can see"]
    input["Input"] --> predict["Prediction"]
    predict -->|commands| net
    predict --> replica
    replica --> scene["Scene builder"]
    scene -->|draw list| mg["MonoGame world"]
    replica --> values["Named values<br/>player.health"] --> ui["Gum interface"]
    ui -->|"named actions"| net
    mg --> window["MonoGame window"]
    ui --> window
```

The client holds a view, not a game. Restarting it loses nothing.

## Drawing

MonoGame owns the window and draws the world. Gum draws the interface on top, in the same
window and the same frame.

- The scene builder turns the replica into an immutable draw list. MonoGame executes it
  and never reads the replica.
- Sprites are ordered so that neighbours share an atlas, which keeps draw calls low.
- Ground layers are cached per map chunk and redrawn only when they change.
- The camera snaps to whole pixels at integer zoom, so tiles have no seams.
- Name plates and damage numbers are part of the world. All other text belongs to Gum.

The editor executes the same draw list with Skia, plus grids and selections on top. Image
tests keep both renderers equal.

## Game interface

Every screen a player sees is a file in the game folder that a game maker can edit: login,
character selection, HUD, inventory, shop and dialogs.

```mermaid
flowchart LR
    tool["Gum tool<br/>drag, resize, restyle"] <--> files[("ui/ in the game folder")]
    editor["CryBits editor"] -->|Edit interface| tool
    files --> pack["Content bundle"] --> client["Client"]
    modules["Modules"] -->|values, actions, widgets| client
```

- **Start from a default.** A new game gets a complete interface and changes what it wants.
- **Values by name.** A widget shows a value such as `player.health` or `target.name`.
- **Actions by name.** A button runs an action such as `rpg.open_inventory`.
- **Own look.** Frames, buttons and bars use the game's images, with borders that stretch
  without blurring.
- **Lists.** Inventory, shop and party repeat one item design. CryBits supplies the item
  grid with icons, stack counts, tooltips and drag and drop.
- **Custom widgets.** A module can add a C# widget for something unusual, such as a skill
  tree.

An unknown value, action or image is a content problem, reported before the game starts.

Values are read-only and actions send commands, so a button shows "waiting" until the
server answers. How names are written in a Gum file is decided in the first prototype.

## Input

Keys, mouse and gamepad map to named actions, and actions map to commands. Players can
rebind them. A focused text box always wins over game keys.

Keyboard, mouse, gamepad and sound all come from MonoGame. The interface gets input first and
the game gets what is left.

## Single-player

The client starts the real server in-process and connects over loopback. Same rules,
same save format, SQLite file.
