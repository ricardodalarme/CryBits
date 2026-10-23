---
name: monogame-camera
description: Camera and viewport handling in MonoGame for the CryBits migration: world transform via SpriteBatch.Begin transformMatrix, view/projection matrices, camera follow, world<->screen transforms, and pixel snapping.
license: MIT
---

# MonoGame Camera & World Transforms

SFML used `window.SetView(view)` to define a camera. MonoGame has **no View class**; cameras are `Matrix` transforms passed to `SpriteBatch.Begin(transformMatrix: ...)`.

## Basic follow-camera (2D)

```csharp
public Matrix GetViewMatrix(Vector2 cameraPosition, float zoom = 1f)
{
    var t = Matrix.CreateTranslation(-cameraPosition.X, -cameraPosition.Y, 0);
    var s = Matrix.CreateScale(zoom, zoom, 1);
    return s * t;                     // s * t = scale then translate
}
```
Draw:
```csharp
_spriteBatch.Begin(transformMatrix: GetViewMatrix(cam.Position));
// world-space draws
_spriteBatch.End();

// Screen space (UI) on top:
_spriteBatch.Begin(transformMatrix: Matrix.Identity);
// HUD draws
_spriteBatch.End();
```

## Half-pixel offset & pixel-perfect look (optional)

For crisp snapping on desktop GL, some engines apply the classic half-pixel offset:
```csharp
var halfPixel = Matrix.CreateTranslation(-0.5f, -0.5f, 0);
// combine: halfPixel * s * t
```
Not always needed; keep it simple, verify visually.

## World -> screen and screen -> world transforms

MonoGame `SpriteBatch.Begin(transformMatrix: M)` maps world coords into screen via M. To convert a mouse position to world:

```csharp
Matrix inverse;
Matrix.Invert(viewMatrix, out inverse);
Vector3 world = Vector3.Transform(new Vector3(mouse.X, mouse.Y, 0), inverse);
var worldPos = new Vector2(world.X, world.Y);
```

The inverse lets you do pick/tile-under-mouse math exactly like CryBits' `(int)(px / Grid) + ViewportTileX` patterns, but properly for zoom/translation.

## Viewport vs transform matrix

- `GraphicsDevice.Viewport` controls the drawing surface rectangle (use for splitscreen/multi-window).
- Camera positioning/zooming: use `transformMatrix` in Begin.
- Editors' PanAndZoom math (`ViewportTileX = -OffsetX / (Grid * ZoomX)`) can stay as-is for the *editors*, because there the MonoGame surface is authored by `MonoGameControl`; inside the hosted game, emulate the same camera with `transformMatrix`.

## Camera bounds / clamping (classic)

Clamp `cameraPosition` so the view stays inside the map:
```csharp
var viewHalfW = viewport.Width / (2f * zoom);
var viewHalfH = viewport.Height / (2f * zoom);
cameraPosition.X = MathHelper.Clamp(cameraPosition.X, viewHalfW, mapWorldWidth - viewHalfW);
```
Use `MathHelper.Clamp` (MonoGame) — there's no SFML `clamp`.

## Where to read

- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_FitCameraToScene.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/camera/HowTo_Understand_Different_Camera_Modes.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/graphics/HowTo_TransformPoint.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/whatis/graphics/WhatIs_Viewport.md`