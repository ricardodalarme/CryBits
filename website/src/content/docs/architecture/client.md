---
title: "Client"
---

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
- Map layers are cached per map chunk and rebuilt only when the chunk or the layer list changes.
  Ground layers are drawn below characters and fringe layers above them.
- The camera snaps to whole pixels at integer zoom, so tiles have no seams.
- Name plates and damage numbers are part of the world. All other text belongs to Gum.

The editor executes the same draw list with Skia, plus grids and selections on top. Image
tests keep both renderers equal.

## Characters and animation

A character is a stack of layers, such as body, hair, clothes and weapon. Each layer's sheet
has named animations in 1, 4 or 8 directions
([ADR-080](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0080-characters-are-layers-with-named-animations.md)).

```mermaid
flowchart LR
    state["Replica<br/>walking, facing left,<br/>iron sword"] --> pick["Choose animation,<br/>direction and frame"]
    look["Look: layers and colours"] --> pick
    pick --> list["Draw list"]
```

The server sends what a character is doing. It never sends frames.

## Effects and atmosphere

- **Visual effects** combine sprites, particles, light, shake, flash and sound. A spell, hit,
  event or script starts one by name
  ([ADR-081](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0081-visual-effects-are-content.md)).
- **Maps** have music, ambient light, light sources, weather and fog.
- **Day and night** follow a clock owned by the server. Events and NPCs can use it.
- Effects have a budget, and players can reduce flashing and shaking.

None of this changes the game's state, so it may use ordinary random numbers and time.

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
server answers. In a Gum file, a widget's name is a custom string
variable: `ValueName` on a label and `ActionName` on a button. A screen sets it per
instance, for example `HealthLabel.ValueName = player.health` or
`InventoryButton.ActionName = rpg.open_inventory`. An unknown name fails at load.

## Windows

Each window is a class deriving from `ClientWindow`, in the folder of its feature, `CryBits.Client/<Feature>`, or in `Screens/<Name>` when it belongs to no feature. It holds
declares the names its screen file binds and reads its own keys. What two windows need is a
small class in its feature folder or `Screens`, reached through `ScreenContext.Shared<T>()`. `ScreenList` alone opens,
closes and feeds them.

What the player knows about the world is not kept in windows. Each feature registers its own state class without
MonoGame or Gum (`TradeState`, `PartyState`, `DialogueState`) with `ClientBuilder.AddState<T>()`; the client makes
it on entering the world and throws it away on leaving, so nothing is cleared by hand. Windows read the state
they need with `ScreenContext.State<T>()` and never keep it. Where the player is (signing in, choosing a
character, in the world) is a `ClientScreen` value.

To add one, make the folder and add one `AddWindow` line: in `Startup/BuiltInWindows.cs` for the engine, or in
a client module's `Configure` for a game. A shared module declares the names its screen files use with
`AddWindowValue`, `AddWindowPercent`, `AddWindowFlag`, `AddWindowList` and `AddWindowAction`; the content
check reads them from the game model. A game's key is a named action with a default key, added with
`AddInputAction` or `BindCommand`, so players can change it in the settings.

## Input

Keys, mouse and gamepad map to named actions, and actions map to commands. Players can
rebind them. A focused text box always wins over game keys.

Keyboard, mouse, gamepad and sound all come from MonoGame. The interface gets input first and
the game gets what is left.

## Single-player

`Client.Desktop` starts the server program as a local process and connects over loopback.
Same rules, same save format, SQLite file. The client never contains server code.
