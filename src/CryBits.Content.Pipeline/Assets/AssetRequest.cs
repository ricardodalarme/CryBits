using CryBits.Content.Assets;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Assets;

/// <summary>
/// One asset the compiler must process, resolved from the asset manifest.
/// </summary>
/// <remarks>
/// The request carries authoring metadata only: the source file, the render pivot, animation frames,
/// font coverage, and audio loop metadata. Identity and content hash are the compiler's output, not
/// the author's input.
/// </remarks>
/// <param name="Id">The stable asset identity.</param>
/// <param name="Kind">The kind of asset.</param>
/// <param name="SourcePath">The absolute source file path.</param>
/// <param name="SourceName">The root-relative source path used in diagnostics.</param>
/// <param name="PivotX">The horizontal pivot in pixels.</param>
/// <param name="PivotY">The vertical pivot in pixels.</param>
/// <param name="Frames">The authored animation frames.</param>
/// <param name="FontSizes">The pixel sizes of a font atlas.</param>
/// <param name="FontCodepoints">The explicit codepoints a font must cover.</param>
/// <param name="Audio">The authored audio metadata, if any.</param>
/// <param name="Sheet">The named animation definition of a sprite sheet, if any.</param>
internal sealed record AssetRequest(
    AssetId Id,
    AssetKind Kind,
    string SourcePath,
    string SourceName,
    int PivotX,
    int PivotY,
    ImmutableArray<AnimationFrame> Frames,
    ImmutableArray<int> FontSizes,
    ImmutableArray<int> FontCodepoints,
    AudioRequest? Audio,
    SpriteSheetDefinition? Sheet = null);

/// <summary>
/// Authored audio metadata that a container may not expose without decoding.
/// </summary>
/// <param name="SampleRate">The declared sample rate, or <see langword="null"/> to read the WAV header.</param>
/// <param name="Channels">The declared channel count, or <see langword="null"/> to read the WAV header.</param>
/// <param name="DurationMs">The declared duration in milliseconds.</param>
/// <param name="LoopStart">The loop start frame.</param>
/// <param name="LoopEnd">The loop end frame, exclusive.</param>
internal sealed record AudioRequest(
    int? SampleRate,
    int? Channels,
    long? DurationMs,
    long? LoopStart,
    long? LoopEnd);
