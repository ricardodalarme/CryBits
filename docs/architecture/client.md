# Client

```mermaid
flowchart TB
    net["Network thread"] -->|snapshots, events| replica["Replica world<br/>what the player can see"]
    input["Input"] --> predict["Prediction"]
    predict -->|commands| net
    predict --> replica
    replica --> scene["Scene builder"]
    scene -->|draw list| mg["MonoGame renderer"]
    replica --> hud["HUD view models"] --> ui["Avalonia HUD"]
    mg --> window["Window"]
    ui --> window
```

The client holds a view, not a game. Restarting it loses nothing.

## Drawing

MonoGame draws the world. Avalonia owns the window and draws the HUD over it.

- The scene builder turns the replica into an immutable draw list. MonoGame executes it
  and never reads the replica.
- Sprites are ordered so that neighbours share an atlas, which keeps draw calls low.
- Ground layers are cached per map chunk and redrawn only when they change.
- The camera snaps to whole pixels at integer zoom, so tiles have no seams.
- Text and the HUD belong to Avalonia, except name plates and damage numbers.

How a MonoGame frame reaches the Avalonia window is still open. The first attempt draws
offscreen and copies the frame into an image, which fits the existing
`IRendererSurfaceSource`. The alternatives are in
[ADR-062](../decisions/0062-monogame-draws-the-game-skia-draws-the-editor.md).

The editor executes the same draw list with Skia, plus grids and selections on top. Image
tests keep both renderers equal.

## HUD

Panels are Avalonia controls provided by modules. A game changes colours and images
with a theme, moves or hides panels with a layout file, and replaces a panel by
registering its own.

View models read the replica and send commands. They never change game state directly,
so a button shows "waiting" until the server answers.

## Input

Keys, mouse and gamepad map to named actions, and actions map to commands. Players can
rebind them. A focused text box always wins over game keys.

Keyboard and mouse come from Avalonia, because it owns the window. Gamepads and sound come
from MonoGame.

## Single-player

The client starts the real server in-process and connects over loopback. Same rules,
same save format, SQLite file.
