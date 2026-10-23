---
name: fontstashsharp
description: Render actual TTF fonts (Georgia.ttf) with FontStashSharp in MonoGame for the CryBits migration. Load TTF bytes, get a SpriteFontBase per size, draw with SpriteBatch.DrawString, measure for alignment, and outline/stroke. Replaces the SFML Font/Text and AVOIDS MonoGame spritefonts.
license: MIT
---

# FontStashSharp — TTF fonts for MonoGame

CryBits renders `Graphics/Fonts/Georgia.ttf` with SFML `Font`/`Text`. MonoGame's built-in approach (`.spritefont`) rasterizes TTF at build time into bitmaps — the user explicitly wants to keep loading the real `.ttf`. Use **FontStashSharp.MonoGame**.

## Package & namespace

```xml
<PackageReference Include="FontStashSharp.MonoGame" />
```
(namespace `FontStashSharp`; NuGet package name `FontStashSharp.MonoGame`, latest 1.x — add its version to `Directory.Packages.props` centrally.)

Docs: `https://fontstashsharp.github.io/FontStashSharp/`

## Setup: FontSystem + load TTF once per app

```csharp
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

private FontSystem _fontSystem;

// In LoadContent (or lazily after a GraphicsDevice exists):
_fontSystem = new FontSystem();
_fontSystem.AddFont(File.ReadAllBytes(Path.Combine(Directories.Fonts.FullName, "Georgia.ttf")));
// Optional: _fontSystem.AddFont(bytes2) for fallbacks.

// Get a font at a pixel size (reuse across frames):
SpriteFontBase font10 = _fontSystem.GetFont(10);   // size in pixels
SpriteFontBase font18 = _fontSystem.GetFont(18);
```

## Draw text — extension method on SpriteBatch

```csharp
_spriteBatch.DrawString(font10, "Hello", new Vector2(x, y), Color.White);
```

Signature (key params):
```csharp
float DrawString(this SpriteBatch batch, SpriteFontBase font, string text, Vector2 position, Color color,
                 float rotation = 0, Vector2 origin = default, Vector2? scale = null,
                 float layerDepth = 0, float characterSpacing = 0, float lineSpacing = 0,
                 TextStyle textStyle = TextStyle.None,
                 FontSystemEffect effect = FontSystemEffect.None, int effectAmount = 0);
```

## Alignment (like SFML `GetLocalBounds().Width` hacks / TextAlign)

FontStashSharp has no alignment param — measure then offset:

```csharp
Vector2 size = font.MeasureString(text);
int x = text is left? 0 : (left/right off):
// mirror the old logic:
//  Center: x -= (int)size.X / 2
//  Right:  x -= (int)size.X
_spriteBatch.DrawString(font, text, new Vector2(x, y), color);
```

## Outline (SFML `OutlineColor`/`OutlineThickness` parity)

- `FontSystemEffect.Stroked`, `effectAmount` = outline width in px:
```csharp
_spriteBatch.DrawString(font, text, pos, Color.White,
    effect: FontSystemEffect.Stroked, effectAmount: 1);
```
- NOTE: stroke uses the **same color** as fill. For distinct fill/outline colors, draw twice (outline color stroked underneath + fill on top offset, like SFML's outlineOn).
- `FontSystemEffect.Blurry` for glow/shadow.

## Line height & measuring for Iguina's IRenderer

- `font.MeasureString(text)` -> `Vector2` (width,height).
- Line height: `font.MeasureString("Ag").Y` (approx) or compute per available API; FontStashSharp exposes `GetGlyphs`/`TextBounds` for precise layout. Iguina's `IRenderer.MeasureText(text, fontId, fontSize, spacing)` and `GetTextLineHeight` should be implemented against these.

## Design for CryBits

- Replace `Fonts.Default` (SFML `Font`) with a static `FontSystem` singleton (`Fonts.Default` -> `SpriteFontBase` at sizes used) OR keep `Fonts` returning sized fonts. Keep the constant path `Directories.Fonts.FullName + "Georgia.ttf"`.
- Thread-safety: FontStashSharp font system/atlas is meant for the render thread; load fonts once (in LoadContent or on first use with a lock).
- Font sizes in CryBits were `CharacterSize = 10` fixed in the batch; keep a default-size font instance cached to avoid per-frame `GetFont` cost (it's cheap but cache anyway).

## Avoid

- `Content.Load<SpriteFont>` — that's the `.spritefont` bitmapped path; do not use for CryBits.
- MonoGame's own `SpriteFont` type for game text.

## Where to read

- Official site docs (API, effects, settings): `https://fontstashsharp.github.io/FontStashSharp/`
- Repo: `https://github.com/rds1983/FontStashSharp`
- MonoGame spritefont doc (only to know what we're NOT using): `~/Git/docs.monogame.github.io/articles/getting_started/content_pipeline/adding_ttf_fonts.md`