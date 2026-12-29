using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Assets;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Reads the asset manifest and resolves every entry to an <see cref="AssetRequest"/>.
/// </summary>
/// <remarks>
/// <para>
/// The manifest is the bridge between authoring metadata and binary assets. It is the only place a
/// source path is authored, and the path never leaves the compiler: the compiled manifest and the
/// bundle carry identities and content hashes instead.
/// </para>
/// <para>
/// Entries are returned sorted by <see cref="AssetId"/>, and a duplicate identity is reported and
/// dropped so the rest of the file still compiles.
/// </para>
/// </remarks>
internal static class AssetManifestLoader
{
    /// <summary>The manifest file name at the authoring root.</summary>
    internal const string ManifestFileName = "assets.json";

    /// <summary>Reads and maps the asset manifest.</summary>
    /// <param name="authoringRoot">The authoring root.</param>
    /// <param name="assetRoot">The asset root that manifest paths resolve against.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The asset requests in identity order.</returns>
    internal static ImmutableArray<AssetRequest> Load(
        string authoringRoot,
        string assetRoot,
        CompileDiagnosticBag diagnostics
    )
    {
        ArgumentNullException.ThrowIfNull(authoringRoot);
        ArgumentNullException.ThrowIfNull(assetRoot);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var path = Path.Combine(authoringRoot, ManifestFileName);
        if (!File.Exists(path))
        {
            return [];
        }

        var document = AuthoringJson.Read(
            path,
            ManifestFileName,
            AuthoringJsonContext.Default.AssetManifestDocumentDto,
            diagnostics
        );
        if (document?.Assets is not { } entries || entries.Count == 0)
        {
            return [];
        }

        var byId = new Dictionary<AssetId, AssetRequest>(entries.Count);
        foreach (var dto in entries)
        {
            var source = CompileSources.Asset(ManifestFileName, Guid.Empty);
            var id = AuthoringValues.RequiredGuid(diagnostics, dto?.Id, source, "assets[].id");
            if (id == Guid.Empty)
            {
                continue;
            }

            var entrySource = CompileSources.Asset(ManifestFileName, id);
            if (!AuthoringValues.TryParseEnum<AssetKind>(dto!.Kind, out var kind))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.UnknownEnum,
                    FormattableString.Invariant(
                        $"The asset kind '{dto.Kind ?? "<missing>"}' is not defined by the content model."
                    ),
                    entrySource,
                    FormattableString.Invariant($"Use one of: {string.Join(", ", Enum.GetNames<AssetKind>())}.")
                );
                continue;
            }

            var relative = AuthoringValues.OptionalText(dto.Path);
            if (relative is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    "The asset entry requires a source path.",
                    entrySource,
                    "Set 'path' to a file relative to the asset root."
                );
                continue;
            }

            if (!AuthoringPaths.TryResolve(assetRoot, relative, out var sourcePath, out var pathError))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    pathError!,
                    entrySource,
                    "Use a relative path such as 'textures/ui.png' that stays inside the asset root."
                );
                continue;
            }

            var request = MapRequest(dto, kind, id, sourcePath, relative, entrySource, diagnostics);
            if (request is null)
            {
                continue;
            }

            if (byId.TryAdd(request.Id, request))
            {
                continue;
            }

            diagnostics.Error(
                CompileDiagnosticCodes.DuplicateId,
                FormattableString.Invariant($"The asset identity '{id:D}' is declared twice."),
                entrySource,
                "Keep one manifest entry per asset identity."
            );
        }

        var ordered = new AssetRequest[byId.Count];
        byId.Values.CopyTo(ordered, 0);
        Array.Sort(ordered, static (left, right) => left.Id.CompareTo(right.Id));
        return ImmutableArray.Create(ordered);
    }

    /// <summary>Reads the manifest entries leniently, as the tools list them.</summary>
    /// <param name="manifestPath">The absolute path of assets.json.</param>
    /// <returns>The entries in file order, skipping entries without an identity or path.</returns>
    /// <exception cref="ContentToolException">The file cannot be read or is not a valid manifest.</exception>
    internal static IReadOnlyList<AssetManifestEntry> ReadEntries(string manifestPath)
    {
        if (!File.Exists(manifestPath))
        {
            return [];
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(manifestPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ContentToolException(
                "content.asset.manifest-read-failed",
                FormattableString.Invariant($"assets.json could not be read: {exception.Message}"),
                exception
            );
        }

        ReadOnlySpan<byte> text = bytes;
        if (text.StartsWith("\uFEFF"u8))
        {
            text = text[3..];
        }

        System.Text.Json.Nodes.JsonObject root;
        try
        {
            root =
                System.Text.Json.Nodes.JsonNode.Parse(
                    text,
                    documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }
                ) as System.Text.Json.Nodes.JsonObject
                ?? throw new ContentToolException(
                    "content.asset.manifest-invalid",
                    "assets.json must be a JSON object."
                );
        }
        catch (JsonException exception)
        {
            throw new ContentToolException(
                "content.asset.manifest-invalid",
                FormattableString.Invariant($"assets.json is not valid JSON: {exception.Message}"),
                exception
            );
        }

        if (root["assets"] is not System.Text.Json.Nodes.JsonArray list)
        {
            return [];
        }

        var entries = new List<AssetManifestEntry>();
        foreach (var node in list)
        {
            if (node is not System.Text.Json.Nodes.JsonObject entry)
            {
                continue;
            }

            var idText = ManifestString(entry, "id");
            var path = ManifestString(entry, "path");
            var kind = ManifestString(entry, "kind");
            if (idText is null || path is null || !Guid.TryParse(idText, out var id) || id == Guid.Empty)
            {
                continue;
            }

            entries.Add(new AssetManifestEntry(new AssetId(id), path, kind));
        }

        return entries;
    }

    private static string? ManifestString(System.Text.Json.Nodes.JsonObject entry, string field)
    {
        if (entry[field] is not { } node)
        {
            return null;
        }

        if (node is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text))
        {
            return text;
        }

        throw new ContentToolException(
            "content.asset.manifest-invalid",
            FormattableString.Invariant($"assets.json field '{field}' must be a string.")
        );
    }

    /// <summary>Maps one manifest entry to an asset request.</summary>
    /// <remarks>
    /// Pivot and frame values are validated here, before any descriptor exists, so a negative pivot or
    /// a zero-size, zero-duration, negative-origin frame becomes an <c>invalid-value</c> diagnostic
    /// instead of an exception from an <see cref="AssetDescriptor"/> constructor.
    /// </remarks>
    private static AssetRequest? MapRequest(
        AssetDto dto,
        AssetKind kind,
        Guid id,
        string sourcePath,
        string relative,
        string source,
        CompileDiagnosticBag diagnostics
    )
    {
        var frames = MapFrames(dto.Frames, source, diagnostics);
        SpriteSheetDefinition? sheet = null;
        if (dto.Sheet is not null)
        {
            if (kind == AssetKind.SpriteSheet)
            {
                sheet = MapSheet(dto.Sheet, frames.Length, source, diagnostics);
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The asset kind '{kind}' cannot declare a sprite sheet definition."),
                    source,
                    "Remove 'sheet' or change 'kind' to 'spriteSheet'."
                );
            }
        }

        var fontSizes = ImmutableArray<int>.Empty;
        var fontCodepoints = ImmutableArray<int>.Empty;

        if (kind == AssetKind.Font)
        {
            fontSizes = MapFontSizes(dto.Font, source, diagnostics);
            fontCodepoints = MapFontCodepoints(dto.Font, source, diagnostics);
        }

        var audio = dto.Audio is { } audioDto ? new AudioRequest(audioDto.LoopStart, audioDto.LoopEnd) : null;

        var pivotX = dto.PivotX ?? 0;
        var pivotY = dto.PivotY ?? 0;
        if (pivotX < 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The sprite pivot X {pivotX} is negative."),
                source,
                "Use a non-negative pivot offset in pixels."
            );
            pivotX = 0;
        }

        if (pivotY < 0)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The sprite pivot Y {pivotY} is negative."),
                source,
                "Use a non-negative pivot offset in pixels."
            );
            pivotY = 0;
        }

        return new AssetRequest(
            new AssetId(id),
            kind,
            sourcePath,
            relative,
            pivotX,
            pivotY,
            frames,
            fontSizes,
            fontCodepoints,
            audio,
            sheet
        );
    }

    private static ImmutableArray<AnimationFrame> MapFrames(
        List<FrameDto>? dtos,
        string source,
        CompileDiagnosticBag diagnostics
    )
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var frames = new List<AnimationFrame>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var frameSource = CompileSources.Entry(source, FormattableString.Invariant($"frames[{i}]"));
            var dto = dtos[i];
            var x = AuthoringValues.Int(diagnostics, dto?.X, frameSource, "x");
            var y = AuthoringValues.Int(diagnostics, dto?.Y, frameSource, "y");
            var width = AuthoringValues.Int(diagnostics, dto?.Width, frameSource, "width");
            var height = AuthoringValues.Int(diagnostics, dto?.Height, frameSource, "height");
            var duration = AuthoringValues.Int(diagnostics, dto?.DurationTicks, frameSource, "durationTicks");

            var valid = true;
            if (x < 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The frame X origin {x} is negative."),
                    frameSource,
                    "Use a non-negative source X coordinate inside the texture."
                );
                valid = false;
            }

            if (y < 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The frame Y origin {y} is negative."),
                    frameSource,
                    "Use a non-negative source Y coordinate inside the texture."
                );
                valid = false;
            }

            if (width <= 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The frame width {width} is not positive."),
                    frameSource,
                    "Use a positive frame width in pixels."
                );
                valid = false;
            }

            if (height <= 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The frame height {height} is not positive."),
                    frameSource,
                    "Use a positive frame height in pixels."
                );
                valid = false;
            }

            if (duration <= 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The frame duration {duration} is not positive."),
                    frameSource,
                    "Use a positive duration in ticks."
                );
                valid = false;
            }

            if (valid)
            {
                frames.Add(new AnimationFrame(x, y, width, height, duration, dto?.Mirrored ?? false));
            }
        }

        return [.. frames];
    }

    private static SpriteSheetDefinition? MapSheet(
        SpriteSheetDto? dto,
        int frameCount,
        string source,
        CompileDiagnosticBag diagnostics
    )
    {
        if (dto is null)
        {
            return null;
        }

        var sheetSource = CompileSources.Entry(source, "sheet");
        var directionsValue = AuthoringValues.Int(diagnostics, dto.Directions, sheetSource, "directions");
        if (directionsValue is not (1 or 4 or 8))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The sprite sheet direction count {directionsValue} is not 1, 4 or 8."),
                sheetSource,
                "Use 1, 4 or 8 directions for a sprite sheet."
            );
            return null;
        }

        var directions = (SpriteSheetDirections)directionsValue;
        if (dto.Animations is not { Count: > 0 } clips)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "A sprite sheet requires at least one named animation.",
                sheetSource,
                "Add a 'sheet.animations' array with names, frame indices and looping."
            );
            return null;
        }

        var animations = ImmutableArray.CreateBuilder<SpriteSheetAnimation>(clips.Count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var valid = true;
        for (var i = 0; i < clips.Count; i++)
        {
            var clipSource = CompileSources.Entry(sheetSource, FormattableString.Invariant($"animations[{i}]"));
            var clip = clips[i];
            var name = AuthoringValues.Text(diagnostics, clip?.Name, clipSource, "name");
            if (name.Length == 0)
            {
                valid = false;
                continue;
            }

            if (!names.Add(name))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateId,
                    FormattableString.Invariant($"The animation name '{name}' is declared twice."),
                    clipSource,
                    "Give every animation on a sheet a unique name."
                );
                valid = false;
                continue;
            }

            if (clip?.Frames is not { Count: > 0 } indices)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The animation '{name}' requires at least one frame index."),
                    clipSource,
                    "Reference one or more frames declared in 'frames'."
                );
                valid = false;
                continue;
            }

            if (indices.Count % directionsValue != 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant(
                        $"The animation '{name}' lists {indices.Count} frames, which does not divide evenly into {directionsValue} directions."
                    ),
                    clipSource,
                    "List the same number of frames for every direction."
                );
                valid = false;
                continue;
            }

            var clipValid = true;
            for (var index = 0; index < indices.Count; index++)
            {
                var frameIndex = indices[index];
                if (frameIndex < 0 || frameIndex >= frameCount)
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.InvalidValue,
                        FormattableString.Invariant(
                            $"The animation '{name}' references frame {frameIndex}, but the sheet declares {frameCount} frame(s)."
                        ),
                        clipSource,
                        "Use a frame index from 0 through the sheet's frame count minus one."
                    );
                    clipValid = false;
                }
            }

            if (clip?.FrameTicks is { } frameTicks && frameTicks <= 0)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The animation '{name}' frame duration {frameTicks} is not positive."),
                    clipSource,
                    "Set 'frameTicks' to a positive tick count or omit it to use the frame durations."
                );
                clipValid = false;
            }

            var loop = AuthoringValues.Bool(diagnostics, clip?.Loop, clipSource, "loop");
            if (!clipValid)
            {
                valid = false;
                continue;
            }

            var marks = ImmutableArray.CreateBuilder<AnimationMark>();
            foreach (var mark in clip?.Marks ?? [])
            {
                var step = mark?.Step ?? -1;
                var reference = Guid.Empty;
                if (
                    step < 0
                    || step >= indices.Count / directionsValue
                    || !Enum.TryParse<AnimationMarkKind>(mark!.Kind, ignoreCase: true, out var kind)
                    || !Enum.IsDefined(kind)
                    || (mark.Id is { Length: > 0 } text && !Guid.TryParse(text, out reference))
                )
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.InvalidValue,
                        FormattableString.Invariant($"The animation '{name}' has a mark the game cannot read."),
                        clipSource,
                        "Give each mark a step the animation has, a kind of hit, sound or effect, and a valid id."
                    );
                    valid = false;
                    continue;
                }

                marks.Add(new AnimationMark(step, kind, reference));
            }

            animations.Add(
                new SpriteSheetAnimation(name, [.. indices], loop, clip?.FrameTicks, clip?.Next, marks.ToImmutable())
            );
        }

        if (!valid || animations.Count == 0)
        {
            return null;
        }

        if (!names.Contains(SpriteSheetDefinition.IdleAnimationName))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant(
                    $"A sprite sheet definition requires an animation named '{SpriteSheetDefinition.IdleAnimationName}'."
                ),
                sheetSource,
                "Add an 'idle' animation so a missing clip has a fallback."
            );
            return null;
        }

        var anchors = ImmutableArray.CreateBuilder<SheetAnchor>();
        foreach (var anchor in dto.Anchors ?? [])
        {
            if (
                anchor is null
                || !Enum.TryParse<AnchorPoint>(anchor.Point, ignoreCase: true, out var point)
                || point is AnchorPoint.None
                || !Enum.IsDefined(point)
            )
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    "A sheet anchor has no place the game knows.",
                    sheetSource,
                    "Give each anchor a 'point' of hand or head."
                );
                return null;
            }

            anchors.Add(new SheetAnchor(anchor.PictureX, anchor.PictureY, anchor.Mirrored, point, anchor.X, anchor.Y));
        }

        try
        {
            var definition = new SpriteSheetDefinition(directions, animations.ToImmutable(), anchors.ToImmutable());
            definition.ValidateFrames(frameCount);
            return definition;
        }
        catch (ArgumentException exception)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                exception.Message,
                sheetSource,
                "Correct the sprite sheet animation metadata and recompile."
            );
            return null;
        }
    }

    private static ImmutableArray<int> MapFontSizes(FontDto? font, string source, CompileDiagnosticBag diagnostics)
    {
        if (font?.Sizes is not { Count: > 0 } sizes)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.FontInvalid,
                "A font asset requires at least one pixel size.",
                source,
                "Add a 'font.sizes' array such as [16, 24]."
            );
            return [16];
        }

        var ordered = new int[sizes.Count];
        for (var i = 0; i < sizes.Count; i++)
        {
            var size = sizes[i];
            if (size is < 1 or > 512)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.FontInvalid,
                    FormattableString.Invariant($"The font size {size} is outside the supported range 1 through 512."),
                    source,
                    "Use a pixel size between 1 and 512."
                );
                size = 16;
            }

            ordered[i] = size;
        }

        Array.Sort(ordered);
        return [.. ordered.Distinct()];
    }

    private static ImmutableArray<int> MapFontCodepoints(FontDto? font, string source, CompileDiagnosticBag diagnostics)
    {
        var codepoints = new HashSet<int>();
        if (font?.Codepoints is { } explicitCodepoints)
        {
            foreach (var text in explicitCodepoints)
            {
                if (TryParseCodepoint(text, out var codepoint))
                {
                    codepoints.Add(codepoint);
                }
                else
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.FontInvalid,
                        FormattableString.Invariant($"The codepoint '{text}' is not a Unicode scalar value."),
                        source,
                        "Use the U+XXXX form, for example U+00E9."
                    );
                }
            }
        }

        if (font?.Ranges is { } ranges)
        {
            foreach (var range in ranges)
            {
                if (!TryParseRange(range, out var first, out var last))
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.FontInvalid,
                        FormattableString.Invariant($"The codepoint range '{range}' is not valid."),
                        source,
                        "Use the U+XXXX-U+YYYY form with an ascending range."
                    );
                    continue;
                }

                for (var codepoint = first; codepoint <= last; codepoint++)
                {
                    if (Rune.IsValid(codepoint))
                    {
                        codepoints.Add(codepoint);
                    }
                }
            }
        }

        var ordered = new int[codepoints.Count];
        codepoints.CopyTo(ordered);
        Array.Sort(ordered);
        return ImmutableArray.Create(ordered);
    }

    /// <summary>Parses <c>U+XXXX</c> or bare hexadecimal codepoint text.</summary>
    /// <param name="text">The authored text.</param>
    /// <param name="codepoint">The parsed codepoint.</param>
    /// <returns><see langword="true"/> when the text is one Unicode scalar value.</returns>
    internal static bool TryParseCodepoint(string? text, out int codepoint)
    {
        codepoint = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var digits = text.AsSpan().Trim();
        if (digits.StartsWith("U+", StringComparison.OrdinalIgnoreCase))
        {
            digits = digits[2..];
        }

        if (
            !int.TryParse(
                digits,
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,
                out var value
            )
        )
        {
            return false;
        }

        if (!Rune.IsValid(value))
        {
            return false;
        }

        codepoint = value;
        return true;
    }

    /// <summary>Parses <c>U+XXXX-U+YYYY</c> or <c>XXXX-YYYY</c> range text.</summary>
    /// <param name="text">The authored text.</param>
    /// <param name="first">The inclusive first codepoint.</param>
    /// <param name="last">The inclusive last codepoint.</param>
    /// <returns><see langword="true"/> when the range is valid and ascending.</returns>
    internal static bool TryParseRange(string? text, out int first, out int last)
    {
        first = 0;
        last = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var separator = text.IndexOf('-', StringComparison.Ordinal);
        if (separator <= 0 || separator == text.Length - 1)
        {
            return false;
        }

        if (!TryParseCodepoint(text[..separator], out first) || !TryParseCodepoint(text[(separator + 1)..], out last))
        {
            return false;
        }

        return first <= last;
    }
}
