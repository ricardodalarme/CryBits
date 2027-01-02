---
name: building-game-client
description: Builds the CryBits game window with MonoGame and the game interface with Gum, covering the game loop, draw lists, cameras, animation, visual effects, audio, input, prediction and interpolation. Use when changing src/CryBits.Client*, src/CryBits.Rendering, HUD, screens or a game's ui folder.
---

# Building the game client

Read `website/src/content/docs/architecture/client.md`. MonoGame owns the window, input and sound. Gum draws the
interface inside it. Avalonia is only for the editor.

Before using MonoGame or Gum APIs, read the documentation for the versions in
`Directory.Packages.props`. Both change often, and Gum has older APIs with similar names. A
working prototype of both in one window is in `.work/research/spikes/gum-window/`.

## World

- Replica world, then an immutable draw list, then the renderer. The renderer never reads the
  replica, and MonoGame types stay in the backend and client modules.
- The editor draws the same list with Skia. New drawing features need both, and an image test
  that compares them.
- Sort by layer, then texture. Draw with one `SpriteBatch` pass per state change. Cache ground
  per chunk. Point sampling, whole-pixel camera, padding between atlas tiles.
- Create textures and buffers once and dispose them. Nothing is allocated per frame.
- The simulation runs at a fixed rate and drawing interpolates. Floats are fine here.

## Feel

- Your character moves in the same frame as the key press. Predict, then replay inputs after
  the server's answer. Smooth small corrections and jump on large ones.
- Other characters are drawn between two snapshots.
- Every action has a visible or audible answer at once, even while waiting for the server.
- Animations and visual effects start by name and never decide results (ADR-080, ADR-081).
- Players can reduce flashing and shaking, change volume and rebind keys.

## Interface

- Screens are files in the game's `ui/` folder, changed with the Gum tool. Do not build
  screens in code. Code adds values, actions and unusual widgets.
- Values are read-only names such as `player.health`. Actions send commands.
- An unknown name is a content problem, found before the game starts.
- The interface gets input first. A focused text box wins over game keys.
- Every widget has a stable name, so tests and agents can find it.
- Check 1280x720, 1920x1080 and 2560x1440, with long Portuguese text.

## Add a window

1. `<Feature>/<Name>Window.cs` in `CryBits.Client`, or `Screens/<Name>/` when no feature owns
   it, deriving from `ClientWindow`: override `Kind`, `ToggleAction`, `Bind` and the
   `Read*Keys` methods you need. Register event handlers with `HandleClientEvent<T>` in the module.
2. Keep what the server told in `<Feature>/<Name>State.cs`, a class without MonoGame or Gum; the feature's
   module registers it with `AddState`, and the window reads it through `Context.State<TState>()` and never
   keeps it.
3. One `AddWindow("mygame.<name>", ...)` line in the module's `Configure` (or `Startup/BuiltInWindows.cs`
   for the engine). A key the player can change is added with `AddInputAction` or `BindCommand`.
4. Declare the screen names in the shared module with `AddWindowValue`, `AddWindowPercent`,
   `AddWindowFlag`, `AddWindowList` or `AddWindowAction`.

Never use another window's class: move what both need to its feature folder or `Screens`.

## Prove it

Run the client, take a picture and look at it. A passing test does not show that a screen is
readable. Report frame time (p50 and p99) and draw calls next to the budget.

## Look at it

Tests pass while a screen is visibly broken. After changing a screen, widget or input, use it
in the real window: MCP `start_game`, `open_window`, then `use_window` (open each window you
touched, click its buttons, drag its items). Fix or report every layout problem it lists,
and look at the picture. See `website/src/content/docs/architecture/agents.md`.
