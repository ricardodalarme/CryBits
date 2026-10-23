---
name: avalonia-monogame-editors
description: Host MonoGame inside the Avalonia editors for the CryBits migration using AvaloniaInside.MonoGame. Covers MonoGameControl usage, hosted Game conventions (GraphicsDeviceManager, Content.RootDirectory, no Run()), device reset handling, ResolutionRenderer, content handling, and input routing via Avalonia.
license: MIT
---

# AvaloniaInside.MonoGame — hosting MonoGame in the CryBits Editors

The editors (Map Editor, UI Editor, Tiles Editor, etc.) are Avalonia apps. The user's mandate: **use AvaloniaInside.MonoGame for rendering in the editors**. This skill documents exactly how.

## Reference source (MUST read before use)

- `~/Git/AvaloniaInside.MonoGame/src/AvaloniaInside.MonoGame/MonoGameControl.cs`
- `~/Git/AvaloniaInside.MonoGame/src/AvaloniaInside.MonoGame/ResolutionRenderer.cs`
- Example: `~/Git/AvaloniaInside.MonoGame/src/AvaloniaInside.MonoGameExample/` (Views/MainView.axaml, ViewModels/TestGame1.cs, App.axaml.cs).

## Quick facts from the library source

- `MonoGameControl` is an `Avalonia.Controls.Control` with a `Game?` property (`Microsoft.Xna.Framework.Game`) and a `FallbackBackground` `IBrush`.
- It pumps the game via `game.RunOneFrame()` during each Avalonia render pass, then copies the back buffer to a `WriteableBitmap` and draws it. **Your Game must never call `Run()`.**
- It reads the back buffer with `GraphicsDevice.GetBackBufferData(...)` into a locked `WriteableBitmap` — the same blit concept the old `SfmlRenderBlit` did, but built in.
- `game.GraphicsDevice` is created by MonoGame itself from your `GraphicsDeviceManager`; DO NOT construct a window, and DO NOT call `device.Reset` yourself except through library-expected paths.

## Hosted Game skeleton (for the editors)

```csharp
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

public sealed class MapViewGame : Game      // hosted by MonoGameControl
{
    private readonly GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch;

    public MapViewGame()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";          // optional; only if using pipeline
        // NOTE: no _graphics.PreferredBackBuffer* needed — control sizes the device.
    }

    protected override void LoadContent() { _spriteBatch = new SpriteBatch(GraphicsDevice); }

    protected override void Update(GameTime gameTime) { /* tiles/weather/polling if needed */ base.Update(gameTime); }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.Black);
        _spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        // render map/tiles/world here
        _spriteBatch.End();
        base.Draw(gameTime);
    }
}
```

XAML wiring:
```xml
<axaml:![CDATA[ xmlns:mg="clr-namespace:AvaloniaInside.MonoGame;assembly=AvaloniaInside.MonoGame" ]]>
<mg:MonoGameControl Game="{Binding MapViewGame}" FallbackBackground="Black" />
```
(or set `MonoGameControl.Game` in code-behind, which is simpler for a non-MVVM editor: `var control = new MonoGameControl { Game = _game };`).

## Device reset / resize (let the control handle it)

- Back-buffer sizing is driven by the control's rendered bounds (`ArrangeOverride` -> `device.Reset`). Do not fight it.
- If the device enters `GraphicsDeviceStatus.NotReset`, `MonoGameControl.HandleDeviceReset` resets it automatically and recreates the bitmap.
- Keep the content scaled: use `Video`-independent drawing. To render at a fixed virtual resolution and let the control stretch it, use `ResolutionRenderer`:
```csharp
var res = new ResolutionRenderer(new Point(800, 600), GraphicsDevice)
    { Method = ResizeMethod.Stretch };
res.Begin();  // clear + set virtual render target
// draw world at virtual res
res.End();    // scale + present to back buffer
```
`ResizeMethod` values: `Stretch` (x/y independant), `Pillow` (keep aspect, letterbox), `Fill` (keep aspect, overfill).

## Content in editors

- Textures: reuse `Texture2D.FromFile(GraphicsDevice, path)` for the existing loose `.png` caches — will need the hosted game's `GraphicsDevice` injected (or load lazily on first frame once `GraphicsDevice` is non-null).
- If a content pipeline is desired, keep a `Content/` folder next to the editor output and `CopyToOutputDirectory: Always`; load via `Content.Load<T>`.

## Input — CRITICAL

`MonoGameControl` does **not** forward mouse/keyboard to the game. In the editors:
- Subscribe Avalonia events on the `MonoGameControl` (or a wrapping panel) for `PointerPressed`, `PointerMoved`, `PointerReleased`, `PointerWheelChanged`, `KeyDown`, `TextInput`.
- Convert `e.GetPosition(control)` to world/tile coordinates using the game's camera matrix (match the math with the game's `transformMatrix`).
- Feed these into the map/tile editing logic and into Iguina's `IInputProvider` if you embed an interactive Iguina view.
- Do NOT rely on `Keyboard.GetState()`/`Mouse.GetState()` inside the hosted game in editor contexts.

## Migrating the actual editor renderers

- `MapRenderer`/`TileRenderer` previously produced an SFML `RenderTexture` that was blitted. Now they should expose draw methods (`DrawMap(SpriteBatch, ...)`) invoked from the hosted game's `Draw`, and the `SfmlRenderBlit` pipeline is deleted.
- The `DispatcherTimer`-driven render ticks in the editor windows are obsolete — `MonoGameControl` renders continuously. Keep the background simulation `Loop` (network/fog/weather/music) as a separate background process; pass its state to the game's `Update`.
- PanAndZoom: keep `ZoomBorder` as the outer control; put `MonoGameControl` inside it. Note `MonoGameControl` renders its own bitmap scaled, so zoom transforms applied by `ZoomBorder` to a child control can double-scale — verify. Alternative: keep zoom math in the game's camera (cleanest) and let `ZoomBorder` handle only pan or none, or keep both but subtract accordingly, testing visually.

## Where to read

- Library source: `~/Git/AvaloniaInside.MonoGame/src/AvaloniaInside.MonoGame/MonoGameControl.cs`, `ResolutionRenderer.cs`.
- Example wiring: `~/Git/AvaloniaInside.MonoGame/src/AvaloniaInside.MonoGameExample/AvaloniaInside.MonoGameExample/Views/MainView.axaml`.
- CryBits editors baseline (what to replace): `src/CryBits.Editors/Graphics/*`, `Utils/SfmlRenderBlit.cs`, `Forms/Maps/EditorMapsWindow.axaml.cs`.