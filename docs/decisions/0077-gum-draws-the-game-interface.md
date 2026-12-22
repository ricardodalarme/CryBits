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

**Answered by the E04-01 prototype** (`prototypes/GumWindow`, one Mac).

- Content bundle: a Gum project, its images and fonts load from memory.
- High DPI: zoom works. MonoGame 3.8.6 does not appear to ask for a high-DPI window on
  macOS (read from source), so Retina screens likely upscale and blur.
- Chinese, Japanese and Korean: they render with KernSmith, automatic font growth and a
  font that has the glyphs. A game must ship such a font.
- Composition input: MonoGame 3.8.6 does not handle SDL text editing, so there is no inline
  composition, and characters above U+FFFF are dropped.
- Screen readers: neither library appears to expose an accessibility tree.

**Still open.** Windows and Linux, OS display scaling, a real input method, VoiceOver, a
gamepad, and building a screen in the Gum tool.
