---
name: monogame-rendering
description: MonoGame 2D rendering for the CryBits migration: SpriteBatch Begin/Draw/End overloads, Texture2D, rectangles (source/destination), RenderTarget2D, BlendState, SamplerState, Viewport, scissor rects, and drawing primitives (rect fill, lines, grid).
license: MIT
---

# MonoGame 2D Rendering

The core skill for the client game and the editors' map/tile canvases.

## SpriteBatch.Draw — the overload you will use constantly

```csharp
// Full texture at position
_spriteBatch.Draw(Texture2D texture, Vector2 position, Color color);

// Source region -> destination rect, with tint (THE workhorse for CryBits SpriteBatch.Draw)
_spriteBatch.Draw(Texture2D texture, Rectangle destinationRectangle, Rectangle? sourceRectangle, Color color);

// Position + source rect + rotation + origin + scale + effects + layerDepth
_spriteBatch.Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color,
                  float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth);

// Scale as scalar:
_spriteBatch.Draw(Texture2D texture, Rectangle destinationRectangle, Rectangle? sourceRectangle,
                  Color color, float rotation, Vector2 origin, SpriteEffects effects, float layerDepth);
```

Behavior notes when porting SFML:
- The **destination rectangle** defines final size on screen (like SFML `recDestiny`). The **source rectangle** is in texture pixels (like SFML `TextureRect`).
- **Important SFML difference**: if you want a 1:1 source->screen pixel draw, pass the *same* width/height in destination; MonoGame does not auto-scale source to dest unless you give it a different destination size.
- `Color.White` = no tint; pass a tint like `new Color(255, 150, 150, 150)` for alpha/tint combos (see BlendState notes).

## Source rectangle vs destination — exact SFML mapping

SFML SpriteBatch.Draw pattern (`Renderer.Draw(target, texture, source, destiny, color)`):
```csharp
sprite.TextureRect = new IntRect(source.X, source.Y, source.Width, source.Height);
sprite.Position = new Vector2f(destiny.X, destiny.Y);
sprite.Scale = new Vector2f(destiny.Width / (float)source.Width, destiny.Height / (float)source.Height);
```
MonoGame equivalent (single call):
```csharp
_spriteBatch.Draw(texture,
    new Rectangle(destX, destY, destW, destH),
    new Rectangle(srcX, srcY, srcW, srcH),
    color);
```

## Begin() variants — pick correctly per pass

```csharp
_spriteBatch.Begin();                                     // defaults
_spriteBatch.Begin(samplerState: SamplerState.PointClamp);   // pixel-art (no bilinear blur)
_spriteBatch.Begin(samplerState: SamplerState.PointWrap);    // pixel-art + texture repeat
_spriteBatch.Begin(samplerState: SamplerState.LinearWrap);   // smooth repeat
_spriteBatch.Begin(blendState: BlendState.NonPremultiplied); // straight-alpha textures (SFML parity)
_spriteBatch.Begin(transformMatrix: viewMatrix);             // camera (see monogame-camera)
_spriteBatch.Begin(rasterizerState: raster, transformMatrix: matrix);
```

CryBits originals use straight-alpha SFML rendering. To preserve appearance use `BlendState.NonPremultiplied` (SFML premultiplies internally differently). Use `AlphaBlend` (default) when your textures are stored premultiplied.

## RenderTarget2D (was SFML RenderTexture)

```csharp
var target = new RenderTarget2D(GraphicsDevice, width, height);
GraphicsDevice.SetRenderTarget(target);
GraphicsDevice.Clear(Color.Transparent);   // SFML's Clear(color) equivalent
// ... draw ...
GraphicsDevice.SetRenderTarget(null);      // back to back buffer
// Use as a texture:
_spriteBatch.Draw(target, Vector2.Zero, Color.White);
```

- `RenderTarget2D` IS a `Texture2D` (drawable).
- Toggling must always restore the back buffer (`SetRenderTarget(null)`) before presenting.
- Dispose when recreating on resize (never leak: reuse or dispose old).
- For UI layers (the old `UiContext.Target`), this is the replacement.

## Viewport

```csharp
var viewport = GraphicsDevice.Viewport; // Width, Height, X, Y
GraphicsDevice.Viewport = new Viewport(0, 0, w, h); // set custom (splitscreen / resized editor canvases)
```

For split rendering / camera mapping, consider a `Matrix` in `SpriteBatch.Begin` rather than moving viewports (see `monogame-camera`).

## Scissor rectangle (SFML scissor / clip for UI panels)

```csharp
var raster = new RasterizerState { ScissorTestEnable = true };
_spriteBatch.Begin(rasterizerState: raster);
GraphicsDevice.ScissorRectangle = new Rectangle(x, y, w, h);
// draws clipped here
_spriteBatch.End();
```
Dispose `RasterizerState` after use (or cache one).

## Solid rect fills / lines / grids

No built-in shape API. Use a **1x1 white pixel texture** created once:
```csharp
private static Texture2D _pixel;
_pixel = new Texture2D(GraphicsDevice, 1, 1);
_pixel.SetData(new[] { Color.White });
```
Then:
- Filled rect: `_spriteBatch.Draw(_pixel, new Rectangle(x, y, w, h), color);`
- Horizontal line: `_pixel` drawn into `Rectangle(x, y, w, 1)`.
- Vertical line: `Rectangle(x, y, 1, h)`.
- Grid: loop rows/cols drawing thin rects (matches `Renderer.DrawRectangle` semantics).

This replaces CryBits' `Renderer.DrawRectangle` (which drew 4 one-pixel strips) and `Textures.Transparent`/`Grid` usage where applicable.

## Per-frame allocation warning

Avoid `new Rectangle/Vector2` churn in hot loops if you care (C# allocations are cheap-ish but structs here; still prefer cached structs/archetypes). MonoGame is fine with per-frame structs; focus correctness first.

## Local doc pointers

- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_Draw_A_Sprite.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_Draw_Textured_Quad.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_Tile_Sprites.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_Tint_Sprite.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_Create_a_RenderTarget.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_Enable_Anti_Aliasing.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/whatis/graphics/WhatIs_Sprite.md`, `WhatIs_BlendState.md`, `WhatIs_Sampler.md`, `WhatIs_Rasterizer.md`, `WhatIs_Render_Target.md`