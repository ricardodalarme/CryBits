---
name: monogame-content-pipeline
description: MonoGame content pipeline for CryBits migration: .mgcb project, MGCB editor, ContentManager.Load, Texture2D.FromFile runtime loading, audio formats, content builder integration with the csproj, and platform/output settings.
license: MIT
---

# MonoGame Content Pipeline

Gives CryBits two content-loading paths. Migrating agents MUST know both, because CryBits loads loose `.png`/`.ttf`/audio files at runtime today via SFML, while MonoGame prefers the content pipeline.

## Two ways to load

### A) Runtime loading from loose files (CryBits legacy pattern — use for textures)

```csharp
var texture = Texture2D.FromFile(GraphicsDevice, "Content/Tiles/1.png");
```

- No `.xnb` needed; works for png/jpg/etc. Requires a `GraphicsDevice`.
- Payload is decompressed once into CPU memory then uploaded; fine for editor/cache usage.
- NO color key, no mipmaps, no platform optimization (docs: `articles/tutorials/building_2d_games/05_content_pipeline`).
- For sequential cache loads (e.g. `Textures.Tiles[1..n]`), loop `File.Exists` + `Texture2D.FromFile`, exactly like the existing `LoadTextures` helper.

### B) Content pipeline (`.xnb` via ContentManager) — preferred for audio + any static assets

1. A `.mgcb` project references every asset, its importer, processor and options (texture processor, sound processor, etc.).
2. `MonoGame.Content.Builder.Task` (build integration) or the `dotnet mgcb` tool compiles assets into `.xnb` at build time, output to `bin/<config>/<tfm>/Content/`.
3. At runtime: `Content.RootDirectory = "Content";` then `Content.Load<T>("name");`

## MGCB project file shape (what a `Content.mgcb` looks like)

```
#----------------------------- Global Properties ----------------------------#
/outputDir:bin
/intermediateDir:obj
/platform:DesktopGL
/profile:HiDef
/compress:False

#---------------------------------- Content ---------------------------------#
#begin Content/Tiles
/importer:TextureImporter
/processor:TextureProcessor
/processorParam:ColorKeyEnabled=False
/build:Content/Tiles.png
```

Facts to remember:
- Importers: `TextureImporter` (png/jpg/etc.), `EffectImporter` (.fx), `FontDescriptionImporter` (.spritefont), `SoundEffectImporter` (.wav), `Mp3Importer` (.mp3), `SongImporter` (.mp3/.ogg/.wav for songs). Ogg support exists through `SongProcessor`/custom importers; verify exact importer against `~/Git/docs.monogame.github.io/articles/getting_to_know/whatis/content_pipeline/CP_StdImpsProcs.md` for the MonoGame version you use.
- Processors: `TextureProcessor` (`ColorKeyEnabled` default true — set False when you do not want magenta-keyed transparency), `SoundEffectProcessor`, `SongProcessor`.
- `Content.Load<T>` omits the extension and is relative to `Content.RootDirectory`. Loaded assets are cached; `Content.Unload()` disposes pipeline-loaded assets (do NOT dispose them yourself).

## Integrating the build (DesktopGL csproj)

Add to the game/editor project that owns content:

```xml
<ItemGroup>
  <MonoGameContentReference Include="Content\Content.mgcb" />
</ItemGroup>
<ItemGroup>
  <PackageReference Include="MonoGame.Content.Builder.Task" />
  <None Update="Content\**\*.xml"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
</ItemGroup>
```

CryBits operates with **central package management** (`Directory.Packages.props`) — add the package version there, not inline.

`MonoGame.Content.Builder.Task` runs MGCB automatically during build. `dotnet mgcb` / `dotnet mgcb-editor` are the command-line tools:
- `dotnet tool install -g dotnet-mgcb`
- `mgcb /@:Content/Content.mgcb` (response file), `/rebuild`, `/outputDir:...`, `/platform:DesktopGL`, `/profile:HiDef`.

## Audio format notes (critical for CryBits)

- CryBits today loads sounds/music from loose `.wav`/`.ogg` files via SFML at runtime.
- MonoGame `SoundEffect` cannot be `new` from an arbitrary file path. Options in order of safety:
  1. **Content pipeline**: add audio through `.mgcb` (`SoundEffectProcessor` / `SongProcessor`) and `Content.Load<SoundEffect>` / `Content.Load<Song>`.
  2. `SoundEffect.FromStream(Stream, wav, ..., milliseconds, ..., alreadyLooped)` — supports **wav** streams; NOT ogg/mp3.
- Music: `Song` is loaded only via content pipeline (`Content.Load<Song>`); playback via `MediaPlayer` (`MediaPlayer.Play(song)`, `MediaPlayer.Stop()`, `MediaPlayer.Volume`, `MediaPlayer.IsLooped = true`, `MediaPlayer.MediaState`).
- Recommend: convert `.ogg` music/sfx to `.wav` or `.mp3` and route through the pipeline; keep a content-monorepo folder `Content/Audio/`.

## Textures: color key vs. alpha

- The default `TextureProcessor` strips a color key (magenta) — CryBits' existing pngs already have alpha, not color keys, so set `/processorParam:ColorKeyEnabled=False`.
- At runtime `Texture2D.FromFile` keeps full RGBA; premium for alpha.

## Shaders/effects note

CryBits uses none today; if the Weather effects need one, see `articles/tutorials/advanced/2d_shaders/01_introduction/index.md` (MonoGame `.fx` -> compiled with MGCB; `Effect` + `SpriteBatch.Begin(effect: ...)`).

## Local doc pointers

- `~/Git/docs.monogame.github.io/articles/getting_started/content_pipeline/index.md`
- `~/Git/docs.monogame.github.io/articles/getting_started/content_pipeline/content_builder_project.md`
- `~/Git/docs.monogame.github.io/articles/getting_started/content_pipeline/using_mgcb_editor.md`
- `~/Git/docs.monogame.github.io/articles/getting_started/tools/mgcb.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/content_pipeline/HowTo_GameContent_Add.md`
- `~/Git/docs.monogame.github.io/articles/getting_started/content_pipeline/adding_ttf_fonts.md` (spritefonts — we DON'T use; see `fontstashsharp` instead).