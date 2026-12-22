# ADR-062: MonoGame draws the game, Skia draws the editor

**Status:** accepted · 2026-12-22

Confirms ADR-043. The maintainer considered replacing MonoGame with Skia everywhere and
chose to keep MonoGame.

- The client draws the world with MonoGame, which also provides sound.
- The editor draws maps with SkiaSharp.
- Both execute the same draw list from `CryBits.Rendering`. Scene building, camera and
  draw order are shared, so only the last step differs.
- MonoGame owns the game window, and Gum draws the interface inside it (ADR-077). Avalonia
  is used only by the editor.

**Why.** MonoGame is a proven game framework with shaders, sound and gamepad support, and
many C# game developers know it.

**Cost.**
- Two renderers must stay equal. Image tests compare them on the same scenes.
- The client shows no map today: `IRendererSurfaceSource` was meant to place MonoGame inside
  an Avalonia window and has no implementation. It is no longer needed.
