# ADR-077: Gum draws the game's interface

**Status:** accepted · 2026-12-22

Replaces "Avalonia for all UI" in ADR-000 for the game client. The editor keeps Avalonia.

- MonoGame owns the game window. Gum draws every screen inside it: login, character
  selection, HUD, inventory, shop and dialogs.
- The interface is a Gum project in the game folder. Game makers edit it in the Gum tool,
  opened from the CryBits editor, and need no code.
- CryBits supplies a default interface to copy from, an item grid with drag and drop, and a
  way to connect widgets to values and actions by name, such as `player.health`.
- A module may add named values, actions and custom widgets.
- The Gum tool and the Gum packages are pinned to the same version.

**Why.** Game makers could not change their game's screens. The windows were compiled into
the client, and the HUD layout file was never loaded. Gum has a visual editor for Windows,
macOS and Linux, data binding and item lists, and MonoGame's own tutorial uses it. It also
removes the need to show MonoGame inside an Avalonia window, which was never solved.

**Alternatives.**
- Our own editor on Avalonia: full control, but a whole editor to build and maintain.
- Myra: active, with its own designer. Gum's tool and documentation fit game makers better.
- Iguina, used by the legacy engine: no visual editor, so we had to maintain one.

**Checked.** Gum 2026.12.2.1 with MonoGame 3.8.6.1 on .NET 11 drew about 3,300 tiles, a
label, a button, a text box and a scrolling list on one Mac.

**Cost.**
- One person writes most of Gum, and its releases sometimes break things. We pin the
  version. The MIT license allows a fork.
- Game makers use a second program with its own style.
- The Avalonia client screens and the HUD layout format are replaced.

**Still to check in E04-01.** Windows and Linux, high DPI, typing Chinese, Japanese and
Korean, screen reader support, and loading a Gum project from a content bundle.
