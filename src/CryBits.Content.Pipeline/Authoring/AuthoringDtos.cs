using System.Text.Json;
using System.Text.Json.Serialization;

namespace CryBits.Content.Pipeline.Authoring;

internal sealed class ColorDto
{
    public int? R { get; set; }

    public int? G { get; set; }

    public int? B { get; set; }

    public int? A { get; set; }
}

internal sealed class PositionDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public int? WorldX { get; set; }

    public int? WorldY { get; set; }
}

internal sealed class RectDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }
}

internal sealed class MapCopiesDto
{
    public string? Kind { get; set; }

    public int? ResetSeconds { get; set; }
}

internal sealed class MapMinimapDto
{
    public bool? Enabled { get; set; }

    public string? Picture { get; set; }

    public bool? Fog { get; set; }
}

internal sealed class MapDocumentDto
{
    public string? Id { get; set; }

    public string? Zone { get; set; }

    public string? Name { get; set; }

    public RectDto? Bounds { get; set; }

    public string? FightRule { get; set; }

    public MapCopiesDto? Copies { get; set; }

    public MapDeathDto? Death { get; set; }

    public MapMinimapDto? Minimap { get; set; }

    public EnvironmentDto? Environment { get; set; }

    public List<string>? AssetPalette { get; set; }

    public List<SpawnDto>? Spawns { get; set; }

    public List<NpcPlacementDto>? Npcs { get; set; }

    public List<EventPlacementDto>? Events { get; set; }

    public List<WarpDto>? Warps { get; set; }

    public List<AreaDto>? Areas { get; set; }

    public int? Revision { get; set; }

    public List<ChunkDto>? Chunks { get; set; }
}

internal sealed class EnvironmentDto
{
    public string? Music { get; set; }

    public int? Darkness { get; set; }

    public string? Weather { get; set; }

    public string? FogTexture { get; set; }

    public int? WeatherChance { get; set; }

    public int? FogOpacity { get; set; }

    public bool? Indoors { get; set; }

    public string? AmbientSound { get; set; }

    public string? StepSound { get; set; }
}

internal sealed class SpawnDto
{
    public int? Id { get; set; }

    public PositionDto? Position { get; set; }

    public string? Facing { get; set; }

    public string? Kind { get; set; }
}

internal sealed class NpcPlacementDto
{
    public string? Npc { get; set; }

    public PositionDto? Position { get; set; }

    public int? RespawnSeconds { get; set; }

    public PositionDto? NightPosition { get; set; }

    public int? Radius { get; set; }

    public int? Count { get; set; }

    public int? NightCount { get; set; }

    public int? Weight { get; set; }

    public List<SpawnChoiceDto>? Others { get; set; }
}

internal sealed class SpawnChoiceDto
{
    public string? Npc { get; set; }

    public int? Weight { get; set; }
}

internal sealed class EventPlacementDto
{
    public string? Key { get; set; }

    public string? Event { get; set; }

    public PositionDto? Position { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }
}

internal sealed class AreaDto
{
    public int? Id { get; set; }

    public string? Kind { get; set; }

    public RectDto? Rect { get; set; }

    public string? Name { get; set; }

    public string? Trigger { get; set; }

    public WarpTargetDto? Warp { get; set; }

    public List<JsonElement>? Conditions { get; set; }
}

internal sealed class WarpDto
{
    public PositionDto? From { get; set; }

    public WarpTargetDto? Target { get; set; }

    public List<JsonElement>? Conditions { get; set; }
}

internal sealed class WarpTargetDto
{
    public string? Map { get; set; }

    public PositionDto? Position { get; set; }

    public string? Facing { get; set; }
}

internal sealed class ChunkDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public LayerDto? Ground { get; set; }

    public LayerDto? Fringe { get; set; }

    public CollisionDto? Collision { get; set; }

    public List<AttributeDto>? Attributes { get; set; }
}

internal sealed class LayerDto
{
    public List<ushort>? AssetIndex { get; set; }

    public List<ushort>? SourceX { get; set; }

    public List<ushort>? SourceY { get; set; }

    public List<string>? Flags { get; set; }
}

internal sealed class CollisionDto
{
    public List<PositionDto>? Blocked { get; set; }
}

internal sealed class AttributeDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public bool? Blocked { get; set; }

    public int? Light { get; set; }

    public ColorDto? LightColor { get; set; }

    public bool? LightFlickers { get; set; }

    public string? Trigger { get; set; }

    public WarpTargetDto? Warp { get; set; }

    public SpawnDto? Spawn { get; set; }
}

internal sealed class MapDeathDto
{
    public int? ExperiencePercent { get; set; }

    public WarpTargetDto? Respawn { get; set; }
}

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
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(MapDocumentDto))]
[JsonSerializable(typeof(LocalizationDocumentDto))]
[JsonSerializable(typeof(AssetManifestDocumentDto))]
internal sealed partial class AuthoringJsonContext : JsonSerializerContext;
