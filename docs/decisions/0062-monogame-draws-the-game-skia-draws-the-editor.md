# ADR-062: MonoGame draws the game, Skia draws the editor

**Status:** accepted · 2026-12-22

Confirms ADR-043. The maintainer considered replacing MonoGame with Skia everywhere and
chose to keep MonoGame.

- The client draws the world with MonoGame, which also provides sound.
- The editor draws maps with SkiaSharp.
- Both execute the same draw list from `CryBits.Rendering`. Scene building, camera and
  draw order are shared, so only the last step differs.
- Avalonia draws the HUD, menus and the editor's interface.

**Why.** MonoGame is a proven game framework with shaders, sound and gamepad support, and
many C# game developers know it.

**Cost.**
- Two renderers must stay equal. Image tests compare them on the same scenes.
- MonoGame inside an Avalonia window is not built yet: `IRendererSurfaceSource` has no
  implementation, so the client shows no map today.

**Open: how the frame reaches the window.** Ticket E04-01 compares these, in this order:

1. MonoGame draws offscreen and the frame is copied into an Avalonia image. It fits the
   existing interface and lets the HUD overlap the game. The copy costs time every frame.
2. MonoGame shares its GPU texture with Avalonia's compositor. No copy, but it needs
   native work on each system.
3. MonoGame owns the window and the HUD is drawn inside it. The simplest game loop, but
   the Avalonia HUD would need replacing.

Embedding a native child window is not on the list. The HUD must overlap the game, and
Avalonia documents limited support for native embedding on Linux.
