using System.Text.Json;
using System.Text.Json.Serialization;

namespace CryBits.Content.Pipeline.Authoring;

internal sealed class LocalizationDocumentDto
{
    public string? Locale { get; set; }

    public Dictionary<string, string>? Entries { get; set; }
}

internal sealed class AssetManifestDocumentDto
{
    public List<AssetDto>? Assets { get; set; }
}

internal sealed class AssetDto
{
    public string? Id { get; set; }

    public string? Kind { get; set; }

    public string? Path { get; set; }

    public int? PivotX { get; set; }

    public int? PivotY { get; set; }

    public List<FrameDto>? Frames { get; set; }

    public SpriteSheetDto? Sheet { get; set; }

    public FontDto? Font { get; set; }

    public AudioDto? Audio { get; set; }
}

internal sealed class SpriteSheetDto
{
    public int? Directions { get; set; }

    public List<SpriteSheetAnimationDto>? Animations { get; set; }

    public List<SheetAnchorDto>? Anchors { get; set; }
}

internal sealed class SheetAnchorDto
{
    public int PictureX { get; set; }

    public int PictureY { get; set; }

    public bool Mirrored { get; set; }

    public string? Point { get; set; }

    public int X { get; set; }

    public int Y { get; set; }
}

internal sealed class SpriteSheetAnimationDto
{
    public string? Name { get; set; }

    public List<int>? Frames { get; set; }

    public bool? Loop { get; set; }

    public int? FrameTicks { get; set; }

    public string? Next { get; set; }

    public List<AnimationMarkDto>? Marks { get; set; }
}

internal sealed class AnimationMarkDto
{
    public int? Step { get; set; }

    public string? Kind { get; set; }

    public string? Id { get; set; }
}

internal sealed class FrameDto
{
    public bool? Mirrored { get; set; }

    public int? X { get; set; }

    public int? Y { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    public int? DurationTicks { get; set; }
}

internal sealed class FontDto
{
    public List<int>? Sizes { get; set; }

    public List<string>? Ranges { get; set; }

    public List<string>? Codepoints { get; set; }
}

internal sealed class AudioDto
{
    public int? SampleRate { get; set; }

    public int? Channels { get; set; }

    public long? DurationMs { get; set; }

    public long? LoopStart { get; set; }

    public long? LoopEnd { get; set; }
}

/// <summary>
/// Source-generated JSON metadata for every authoring document.
/// </summary>
/// <remarks>
/// Generation is metadata-based and uses camelCase names, no comments, no trailing commas, and
/// case-sensitive property matching. Deserialization never depends on the current culture.
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = false,
    PropertyNameCaseInsensitive = false,
    GenerationMode = JsonSourceGenerationMode.Metadata
)]
[JsonSerializable(typeof(LocalizationDocumentDto))]
[JsonSerializable(typeof(AssetManifestDocumentDto))]
internal sealed partial class AuthoringJsonContext : JsonSerializerContext;
