# W8-D/E — Renderer-Agnostic Draw Lists and MonoGame/Skia Backends

**Branch:** `feat/w8-d-rendering` · **Worktree:** `.slim/worktrees/w8-d-rendering`

## Scope

Create `CryBits.Rendering`, `CryBits.Rendering.MonoGame`, and
`CryBits.Rendering.Skia` (orchestrator scaffolds projects/solution), plus tests:

- `src/CryBits.Rendering/DrawLists/**`
- `src/CryBits.Rendering/Scenes/**`
- `src/CryBits.Rendering/Map/**`
- `src/CryBits.Rendering/Sprites/**`
- `src/CryBits.Rendering/Text/**`
- `src/CryBits.Rendering.MonoGame/**`
- `src/CryBits.Rendering.Skia/**`
- `tests/CryBits.Rendering.Tests/DrawLists/**`
- `tests/CryBits.Rendering.Tests/Scenes/**`
- `tests/CryBits.Rendering.Tests/MonoGame/**`

W8-A must be merged first. Do not edit the solution, props, packages, docs, or
other projects. `CryBits.Rendering` must not reference MonoGame or SkiaSharp.

## Draw-list contract

```csharp
public abstract record DrawCommand;

public sealed record DrawSprite(
    AssetId Asset, RectF Destination, RectF? Source, int Layer, int YSort,
    Rgba Tint, SpriteFlip Flip) : DrawCommand;

public sealed record DrawQuad(
    RectF Destination, Rgba Color, int Layer, int YSort) : DrawCommand;

public sealed record DrawText(
    AssetId Font, string Text, PointF Position, Rgba Color,
    int Layer, int YSort, TextAlign Align) : DrawCommand;

public sealed record DrawNineSlice(
    AssetId Asset, RectF Destination, Thickness Border, Rgba Tint,
    int Layer, int YSort) : DrawCommand;

public sealed record SetScissor(RectI? Rect) : DrawCommand;
public sealed record SetCamera(CameraView Camera) : DrawCommand;

public sealed record DrawList(ImmutableArray<DrawCommand> Commands);
```

- All geometry is integer world units where the simulation requires it; pixels
  are derived at the backend.
- `Rgba` is a renderer-agnostic 32-bit color.
- `CameraView` carries integer world origin, zoom (rational), viewport size.
- No `Microsoft.Xna.*`, SkiaSharp, SFML, or Avalonia types in this project.

## Scene building

- `MapSceneBuilder` builds static per-chunk draw lists from `MapContent` and
  `AssetCatalog`; caches by `(MapId, ContentRevision, ChunkCoord)`.
- Invalidate cache on content revision change or map edit (editor).
- `SceneBuilder` combines:
  1. map ground layer,
  2. ground entities (items/effects),
  3. characters sorted by layer, Y, then stable ID,
  4. map fringe layer,
  5. screen-space effects/overlays.
- Sorting is deterministic: layer, Y ascending, `EntityKey`/stable index.
- Map chunks are not rebuilt per frame.
- Camera follow uses integer interpolation/snapping; no float drift in world
  coordinates.

## MonoGame backend

- `MonoGameRenderer` executes a `DrawList` with `SpriteBatch`.
- `AssetCatalog` -> `Texture2D` cache; upload on content activation, dispose on
  revision switch.
- Pixel art uses `SamplerState.PointClamp`; UI/world text uses baked font atlases.
- `RenderTarget2D` for world/UI composition when needed; always reset the render
  target.
- Shader hooks are explicit and optional; no hidden global effect.
- No per-frame texture creation, no CPU readback for the game viewport.
- Window/viewport resize handled by `GraphicsDeviceManager`/Avalonia host; no
  fixed 800x608 blit.

## Skia backend

- `SkiaMapRenderer` draws map/tileset canvases into an Avalonia
  `ICustomDrawOperation` backed by SkiaSharp.
- No SFML, no MonoGame, no `CopyToImage`, no `Marshal.Copy`.
- Uses the same `MapSceneBuilder` draw lists where practical.
- Chunk draw lists cached and invalidated on edit/content change.
- Zoom/pan are Avalonia transforms; no CPU readback.

## Tests

- Draw-list construction for map, entities, fringe, overlays.
- Deterministic sort order with equal Y/layer.
- Map scene cache hit/invalidate by revision/chunk.
- Camera world<->screen transforms and pixel snapping at integer boundaries.
- MonoGame backend: draw command -> SpriteBatch call mapping with a fake
  graphics device or a headless test harness; no texture creation per frame.
- Skia backend: draw list -> Skia canvas operations with a fake canvas.
- No MonoGame/Skia types in `CryBits.Rendering` (architecture test).
- No SFML/Iguina references.
- Renderer-agnostic golden draw lists for a small fixture map.

## Acceptance

```bash
dotnet build src/CryBits.Rendering/CryBits.Rendering.csproj -c Debug --nologo
dotnet build src/CryBits.Rendering.MonoGame/CryBits.Rendering.MonoGame.csproj -c Debug --nologo
dotnet build src/CryBits.Rendering.Skia/CryBits.Rendering.Skia.csproj -c Debug --nologo
dotnet test tests/CryBits.Rendering.Tests/CryBits.Rendering.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(rendering): add renderer-agnostic draw lists and camera`
2. `feat(rendering): add deterministic map scene builder`
3. `feat(rendering): add monogame backend`
4. `feat(rendering): add skia editor backend`

Each body references `Refs: W8-D`, `W8-E`, or `W8-G`.

## W8-A handoff

- Rendering consumes `ReplicaWorld`/`ReplicaEntity` view state and interpolation
  clocks; it never reads protocol or simulation types.
- Bind UI overlays to `ClientRuntime`'s `ClientEventStream` (ADR-044), not to
  the replica directly.
- MonoGame 3.8.6 is the pinned runtime (ADR-043); sequence the package/solution
  change after the lane that currently owns the shared build files merges.
