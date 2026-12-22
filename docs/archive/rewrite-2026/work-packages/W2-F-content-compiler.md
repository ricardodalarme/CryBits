# W2-F — Content Compiler and Asset Pipeline

**Branch:** `feat/w2-f-content-compiler` · **Worktree:** `.slim/worktrees/w2-f-content-compiler`

## Scope

Create `CryBits.Content.Compiler` (references `Core`, `Content`, `Content.Format`)
and tests:

- `src/CryBits.Content.Compiler/Authoring/**`
- `src/CryBits.Content.Compiler/Assets/**`
- `src/CryBits.Content.Compiler/Maps/**`
- `src/CryBits.Content.Compiler/Bundles/**`
- `src/CryBits.Content.Compiler/Validation/**`
- `src/CryBits.Content.Compiler/Diagnostics/**`
- `tests/CryBits.Content.Tests/Compiler/**`

W2-C, W2-D, and W2-E must be merged first. Do not edit the solution, props,
packages, docs, or other projects. The orchestrator scaffolds the project,
central packages (`SkiaSharp`, `HarfBuzzSharp`), and solution entry.

## Purpose

Turn authored content + source assets into one deterministic `ContentBundle`.
The compiler is a build tool: it may read files, write the bundle, and use
Skia/HarfBuzz; the runtime `CryBits.Content` remains pure.

## Authoring layout

```text
content/
  definitions/*.json      classes, items, npcs, shops, tilesets
  maps/*.json             map metadata + chunks
  rules.json              game rules
  localization/*.json     locale tables
  ui/*.json               HUD documents
assets/
  textures/**             png/jpg
  audio/**                wav/ogg
  fonts/**                ttf
  ui/**                   png
```

- JSON is authoring-only; domain types have no serialization attributes.
- Compiler DTOs live in `Authoring/` with `System.Text.Json` source generation.
- Paths are never identities; every document carries stable typed IDs.
- File enumeration is ordinal-sorted; duplicate IDs are validation errors.

## API

```csharp
public sealed record ContentCompileRequest(
    string AuthoringRoot, string AssetRoot,
    ContentRevision Revision, ContentSchemaVersion SchemaVersion,
    bool Strict = true);

public sealed record ContentCompileResult(
    bool Success, ContentRevision Revision, ContentHash BundleHash,
    ContentHash SchemaHash, ImmutableArray<Diagnostic> Diagnostics,
    string? BundlePath);

public static class ContentCompiler
{
    public static ContentCompileResult Compile(ContentCompileRequest request);
}
```

- No wall clock, no `Guid.NewGuid`, no culture-dependent text in the output.
- Errors block bundle emission; warnings are reported and do not block unless
  `Strict`.
- The revision is supplied by the publisher/editor; the compiler never invents
  one.

## Authoring and validation

1. Load all authoring documents into DTOs, then map to immutable content types.
2. Build a `ContentSnapshot`.
3. Run `ContentValidator.Validate(snapshot)`; merge diagnostics.
4. Fail on errors (and warnings in strict mode).
5. Compile assets, then maps/chunks, then assemble sections.

## Asset pipeline

### Textures / sprites

- Load PNG/JPEG via SkiaSharp; reject zero dimensions.
- Stable `AssetId` from authoring metadata; content hash from the source bytes.
- Deterministic atlas packing:
  - sort by `AssetId` ordinal;
  - shelf/skyline packing into fixed page sizes;
  - no timestamps, no random padding, no hash-order iteration;
  - metadata: page, rect, pivot, animation frames.
- Emit atlas page assets + a manifest with stable ordering.

### Fonts

- Load TTF/OTF via SkiaSharp + HarfBuzzSharp.
- Codepoint set = ASCII + localization/UI glyphs + explicit authoring ranges.
- Rasterize at fixed sizes with fixed antialiasing; deterministic glyph order.
- Emit glyph metrics, kerning, atlas pages; no `.spritefont`.
- Missing glyphs are validation errors for user-visible text.

### Audio

- WAV: normalize to 16-bit PCM mono/stereo; fixed sample rate policy.
- OGG: pass through with hash; no transcoding unless required.
- Metadata: duration, channels, sample rate, loop points.
- Deterministic file ordering; no embedded timestamps.

## Map/chunk compilation

- `MapChunkCodec` (compiler-owned) writes a deterministic chunk payload:
  coord, revision, ground/fringe SoA, collision mask, sparse attributes.
- Palette indices are validated against `MapDefinition.AssetPalette` before
  encoding.
- Manifest order = `MapDefinition.Chunks.All`; attributes sorted by local index.
- Empty chunks are omitted.
- Chunk hash = SHA-256 of the encoded payload; Merkle handled by W2-E.

## Bundle assembly

- Sections: Assets, Definitions, Maps, Rules, Localization, UiDocuments,
  Metadata.
- Section ordering and Merkle are W2-E's responsibility.
- `ContentBundleWriter.Write` produces the `.cbz`; the result includes the
  bundle hash and schema hash.
- No timestamps, paths, machine names, or culture-specific text in any section.

## Determinism

- Same authoring root + asset bytes + revision -> byte-identical bundle.
- Stable ordering everywhere: documents, assets, glyphs, atlas pages, chunks,
  attributes, sections.
- Fixed Skia/HarfBuzz settings and package versions; a version bump is a format
  event.
- Tests compile twice and compare bytes/hashes.

## Diagnostics

Stable codes `content.compile.*` and re-used validation codes. Every diagnostic
has severity, message, source path/id, and a suggested fix. Errors block
emission; warnings are listed in the result.

## Tests

- Compile a small fixture workspace -> golden bundle bytes/hash.
- Deterministic repeat (two compiles byte-identical).
- Validation error blocks emission; warning allowed unless strict.
- Atlas packing: stable page/rect, no overlap, pivot/frame metadata.
- Font atlas: ASCII + non-ASCII glyph, missing-glyph error, deterministic bytes.
- Audio: WAV normalization, OGG passthrough, metadata.
- Map chunk round-trip, palette validation, omitted empty chunks.
- No paths/timestamps/culture in the bundle (byte scan).
- Missing asset, duplicate ID, malformed JSON -> structured diagnostic, no crash.
- No runtime/editor/server dependencies in `CryBits.Content.Compiler` beyond
  Core/Content/Content.Format + Skia/HarfBuzz.

## Acceptance

```bash
dotnet build src/CryBits.Content.Compiler/CryBits.Content.Compiler.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(content): add authoring loader and compile validation`
2. `feat(content): add deterministic texture and font atlases`
3. `feat(content): add map chunk codec and bundle assembly`
4. `test(content): add golden deterministic compilation`

Each body references `Refs: W2-F`.
