---
name: monogame-essentials
description: Core MonoGame game architecture for migrating CryBits: Game class, GraphicsDeviceManager, SpriteBatch lifecycle, ContentManager, game loop (fixed/variable step), namespaces, and the canonical MonoGame project structure. Read before writing any MonoGame code.
license: MIT
---

# MonoGame Essentials

Load this skill before writing or reviewing ANY MonoGame code. It establishes the canonical structure and lifecycle. Domain details live in the other `monogame-*` skills.

## Namespaces (XNA heritage — this catches most beginners)

```csharp
using Microsoft.Xna.Framework;          // Game, GameTime, Color, Vector2, Vector3, Matrix, Rectangle, Point, MathHelper
using Microsoft.Xna.Framework.Graphics; // GraphicsDevice, GraphicsDeviceManager, SpriteBatch, Texture2D, RenderTarget2D, SpriteFont, Viewport, BlendState, SamplerState, RasterizerState, Effect, PrimitiveType
using Microsoft.Xna.Framework.Input;    // Keyboard, Mouse, KeyboardState, MouseState, Keys, ButtonState
using Microsoft.Xna.Framework.Audio;    // SoundEffect, SoundEffectInstance
using Microsoft.Xna.Framework.Media;    // Song, MediaPlayer
using Microsoft.Xna.Framework.Content;  // ContentManager
using Microsoft.Xna.Framework.Input.Touch;
```

MonoGame keeps the XNA namespaces for compatibility. Never use `MonoGame.Framework.*` namespaces in runtime code.

## The Game class — canonical skeleton

```csharp
public class Game1 : Microsoft.Xna.Framework.Game
{
    private GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch;

    public Game1()
    {
        _graphics = new GraphicsDeviceManager(this); // REQUIRED: creates GraphicsDevice
        Content.RootDirectory = "Content";           // defaults to "Content"
        IsMouseVisible = true;
        // Optional tuning:
        // _graphics.PreferredBackBufferWidth  = W;  _graphics.PreferredBackBufferHeight = H;
        // _graphics.SynchronizeWithVerticalRetrace = true; // vsync
        // IsFixedTimeStep = true;  TargetElapsedTime = TimeSpan.FromSeconds(1.0 / 60.0);
    }

    protected override void Initialize()  { /* post-device setup */ base.Initialize(); }
    protected override void LoadContent() { _spriteBatch = new SpriteBatch(GraphicsDevice); /* Content.Load<...> */ }
    protected override void Update(GameTime gameTime) { /* logic, scale by gameTime.ElapsedGameTime */ base.Update(gameTime); }
    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.CornflowerBlue);
        _spriteBatch.Begin();
        // draws...
        _spriteBatch.End();
        base.Draw(gameTime);
    }
}
```

Lifecycle: constructor -> `Initialize` -> (once) `LoadContent` -> loop `Update`/`Draw`. `GraphicsDevice` is available after `Initialize`.

## Every draw must be inside a SpriteBatch.Begin/End pair

```csharp
_spriteBatch.Begin(/*sortMode, blendState, samplerState, depthStencilState, rasterizerState, effect, transformMatrix*/);
_spriteBatch.Draw(...);   // can be many
_spriteBatch.End();
```

Common Begin variants:
- `_spriteBatch.Begin();` — defaults: Deferred sort, AlphaBlend, LinearClamp, null effect, identity matrix.
- Pixel art: `Begin(samplerState: SamplerState.PointClamp)`.
- Behind a camera/world transform: `Begin(transformMatrix: matrix)`.
- UI/straight-alpha textures: `Begin(blendState: BlendState.NonPremultiplied)`.

## Game loop timing

- Fixed step (default): `IsFixedTimeStep = true`, `TargetElapsedTime = TimeSpan.FromSeconds(1/60.0)`. If Update runs long, `IsRunningSlowly` becomes true and MonoGame calls Update extra times.
- Variable step: `IsFixedTimeStep = false`. Scale movement by `(float)gameTime.ElapsedGameTime.TotalSeconds`.
- Movement pattern: `position += speed * (float)gameTime.ElapsedGameTime.TotalSeconds;`.

## ContentManager vs runtime loading

- Content pipeline (`.xnb`): `Content.RootDirectory = "Content";` then `var tex = Content.Load<Texture2D>("path/without/extension");`. Paths are relative to RootDirectory, no extension, forward slashes.
- Runtime from loose files (CryBits pattern): `var tex = Texture2D.FromFile(GraphicsDevice, "path/to/file.png");` — no content pipeline, accessible only where a GraphicsDevice exists.
- Fonts: use FontStashSharp `FontSystem` (see `fontstashsharp` skill), never `.spritefont`.

## Window / device essentials

- Window size: `_graphics.PreferredBackBufferWidth/Height` (set before first `ApplyChanges`), actual `GraphicsDevice.Viewport.Width/Height`.
- Resize handling: respond to `Window.ClientSizeChanged` (or the `Window.AllowUserResizing = true` setting) and call `_graphics.ApplyChanges()` / reset viewport. In editors, `MonoGameControl` handles device reset for you.
- `GraphicsDevice.Viewport` — current viewport (`X`, `Y`, `Width`, `Height`).
- `Game.Exiting` event; `Exit()` to quit.

## Where to read more (local docs)

- `~/Git/docs.monogame.github.io/articles/getting_to_know/whatis/game_loop/index.md`
- `~/Git/docs.monogame.github.io/articles/getting_started/3_understanding_the_code.md`
- `~/Git/docs.monogame.github.io/articles/getting_started/5_adding_basic_code.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/HowTo_VariableStepGameLoop.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/HowTo_ExitNow.md`