---
name: iguina-monogame
description: Implement and use the Iguina MonoGame driver for the CryBits migration. Replaces Iguina.Drivers.Sfml by implementing Iguina.Drivers.IRenderer (DrawTexture, DrawText via FontStashSharp, DrawRectangle, scissor) and Iguina.Drivers.IInputProvider (Mouse/Keyboard), plus wiring into UiContext and the editors' UI previews.
license: MIT
---

# Iguina MonoGame Driver

Iguina is CryBits' game UI library. Today it's driven by `Iguina.Drivers.Sfml` (`SfmlRenderer`, `SfmlInputProvider`). There is **no official `Iguina.Drivers.MonoGame` NuGet**, so this skill documents creating the in-house driver (mirroring `Iguina.Demo.MonoGame` in the upstream repo, but with FontStashSharp for text).

## Where the reference implementation lives

Upstream Iguina repo, folder `Iguina.Demo.MonoGame/` with `MonoGameRenderer.cs` and `MonoGameInput.cs`. Copy the *structure*, then adapt:
- Text via **FontStashSharp** (not `Content.Load<SpriteFont>`).
- Straight-alpha parity: prefer `BlendState.NonPremultiplied` for the UI batch (SFML UI parity), unless all textures are premultiplied.

## The two interfaces to implement

### 1. `Iguina.Drivers.IRenderer`

```csharp
Rectangle GetScreenBounds();                       // return viewport width/height rect
void DrawTexture(string? effectId, string textureId, Rectangle destRect, Rectangle sourceRect, Color color);
Point MeasureText(string text, string? fontId, int fontSize, float spacing);
int  GetTextLineHeight(string? fontId, int fontSize);
void DrawText(string? effectId, string text, string? fontId, int fontSize, Point position,
              Color fillColor, Color outlineColor, int outlineWidth, float spacing);
void DrawRectangle(Rectangle rectangle, Color color);
void SetScissorRegion(Rectangle region);
Rectangle? GetScissorRegion();
void ClearScissorRegion();
Color GetPixelFromTexture(string textureId, Point sourcePosition);
Point? FindPixelOffsetInTexture(string textureId, Rectangle sourceRect, Color color, bool returnNearestColor);
```

Implementation notes with MonoGame primitives:
- Needs a `SpriteBatch`, `GraphicsDevice`, an asset root + a `Texture2D` cache (`Dictionary<string, Texture2D>` loading via `Texture2D.FromFile(device, Path.Combine(assetsRoot, textureId))`) and a `FontSystem` for `fontId -> size` fonts.
- `DrawTexture`: `_spriteBatch.Draw(tex, destRect, srcRect, color)`.
- `DrawRectangle`: draw the cached **1x1 white pixel** texture into `new Rectangle(x, y, w, h)`.
- `DrawText`/`MeasureText`: FontStashSharp (`font = _fonts.GetFont(size)`, `_spriteBatch.DrawString(...)`, `font.MeasureString`). `outlineColor`/`outlineWidth` -> `FontSystemEffect.Stroked` (same-color) OR two-pass draw for distinct outline color.
- Scissor: `RasterizerState { ScissorTestEnable = true }` + `GraphicsDevice.ScissorRectangle`; restart the batch on region change (demo pattern).
- `GetPixelFromTexture`: read with `Texture2D.GetData<Color>()` (cache the array) and index; SFML parity.

Suggested entry API (mirrors `SfmlIguinaSetup`):
```csharp
public static class MonoGameIguinaSetup
{
    public static UISystem Create(GraphicsDevice device, SpriteBatch batch, string themePath,
                                  string systemStylesheetPath, FontSystem fonts);
}
```

### 2. `Iguina.Drivers.IInputProvider`

```csharp
Point GetMousePosition();
bool IsMouseButtonDown(MouseButton btn);          // Iguina.Defs.MouseButton: Left/Right/Wheel
int  GetMouseWheelChange();                       // -1/0/+1 (delta)
int[] GetTextInput();                             // unicode chars pressed this frame
TextInputCommands[] GetTextInputCommands();       // caret nav, backspace, delete, enter...
KeyboardInteractions? GetKeyboardInteraction();
```

Client (MonoGame window) implementation:
- Poll `Mouse.GetState()` for position/buttons; track `ScrollWheelValue` diff for wheel delta.
- Poll `Keyboard.GetState()`, map `Keys` to chars (`ConvertKeyToChar`), track repeat (delay/rate) for `GetTextInput`; map `Keys.Left/Right/Up/Down/Back/Delete/Enter/Home/End` to `TextInputCommands` and `KeyboardInteractions`.
- `Update(float dt)` should drive repeat timing.

Editors (Avalonia) implementation:
- The hosted MonoGame game's `Mouse/Keyboard.GetState()` are unreliable (the real input goes to Avalonia). Build the `IInputProvider` on top of **Avalonia pointer + key + text events** captured in the window (or keep the `StubInputProvider` for the non-interactive UI previews — CryBits already uses a stub for layout/theme previews).

## Wiring in CryBits

`src/CryBits.Client/UI/UiContext.cs` — replace:
```csharp
var renderer = new SfmlRenderer(Target, themePath, new Font(fontPath));   // SFML
var input = new SfmlInputProvider(window);                               // SFML
```
with:
```csharp
var renderer = new MonoGameRenderer(graphicsDevice, spriteBatch, themePath, fontSystem);
var input = new MonoGameInputProvider(); // or Avalonia-based for editors
UISystem = new UISystem(Path.Combine(themePath, "SystemStyle.json"), renderer, input);
```
Keep `LayoutBuilder.BuildScreen`, `Registry`, `PostDraw` etc. unchanged — they consume Iguina's `UISystem`/`Entity` API which does not change.

Draw loop:
- `uiSystem.Update(dt)` each frame (same as today).
- `uiSystem.Draw()` draws into the MonoGame renderer's target. If the UI renders into a `RenderTarget2D`, set it, run `uiSystem.Draw()`, then `SetRenderTarget(null)` and draw the target texture like today's `window.Draw(new Sprite(uiTarget.Texture))`.

Editor previews (`IguinaEditorPreview`): construct the renderer with a `RenderTarget2D` and the editor's `GraphicsDevice`/`SpriteBatch`; keep `StubInputProvider` for the non-interactive layout/theme previews.

## Where to read

- Upstream driver refs: `Iguina.Demo.MonoGame/MonoGameRenderer.cs`, `MonoGameInput.cs` (in `https://github.com/RonenNess/Iguina`).
- Installed package to mirror (structure, namespaces, contracts): `~/.nuget/packages/iguina.drivers.sfml/1.0.0/` and `~/.nuget/packages/iguina/1.1.5/`.
- `monogame-rendering` and `fontstashsharp` skills for the underlying primitives.