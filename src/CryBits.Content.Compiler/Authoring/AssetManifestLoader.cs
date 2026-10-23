using CryBits.Content.Assets;
using CryBits.Content.Compiler.Assets;
using CryBits.Content.Compiler.Diagnostics;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Serialization.Metadata;

namespace CryBits.Content.Compiler.Authoring;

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
        CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(authoringRoot);
        ArgumentNullException.ThrowIfNull(assetRoot);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var path = Path.Combine(authoringRoot, ManifestFileName);
        if (!File.Exists(path))
        {
            return [];
        }

        var document = ReadManifest(path, diagnostics);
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
                        $"The asset kind '{dto.Kind ?? "<missing>"}' is not defined by the content model."),
                    entrySource,
                    FormattableString.Invariant($"Use one of: {string.Join(", ", Enum.GetNames<AssetKind>())}."));
                continue;
            }

            var relative = AuthoringValues.OptionalText(dto.Path);
            if (relative is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    "The asset entry requires a source path.",
                    entrySource,
                    "Set 'path' to a file relative to the asset root.");
                continue;
            }

            var request = MapRequest(dto, kind, assetRoot, relative, entrySource, diagnostics);
            if (byId.TryAdd(request.Id, request))
            {
                continue;
            }

            diagnostics.Error(
                CompileDiagnosticCodes.DuplicateId,
                FormattableString.Invariant($"The asset identity '{id:D}' is declared twice."),
                entrySource,
                "Keep one manifest entry per asset identity.");
        }

        var ordered = new AssetRequest[byId.Count];
        byId.Values.CopyTo(ordered, 0);
        Array.Sort(ordered, static (left, right) => left.Id.CompareTo(right.Id));
        return ImmutableArray.Create(ordered);
    }

    /// <summary>Maps one manifest entry to an asset request.</summary>
    private static AssetRequest MapRequest(
        AssetDto dto,
        AssetKind kind,
        string assetRoot,
        string relative,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        var frames = MapFrames(dto.Frames, source, diagnostics);
        var fontSizes = ImmutableArray<int>.Empty;
        var fontCodepoints = ImmutableArray<int>.Empty;

        if (kind == AssetKind.Font)
        {
            fontSizes = MapFontSizes(dto.Font, source, diagnostics);
            fontCodepoints = MapFontCodepoints(dto.Font, source, diagnostics);
        }

        var audio = dto.Audio is { } audioDto
            ? new AudioRequest(
                audioDto.SampleRate,
                audioDto.Channels,
                audioDto.DurationMs,
                audioDto.LoopStart,
                audioDto.LoopEnd)
            : null;

        return new AssetRequest(
            new AssetId(AuthoringValues.RequiredGuid(diagnostics, dto.Id, source, "id")),
            kind,
            AuthoringPaths.Combine(assetRoot, relative),
            relative,
            dto.PivotX ?? 0,
            dto.PivotY ?? 0,
            frames,
            fontSizes,
            fontCodepoints,
            audio);
    }

    private static ImmutableArray<AnimationFrame> MapFrames(
        List<FrameDto>? dtos,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var frames = new AnimationFrame[dtos.Count];
        for (var i = 0; i < dtos.Count; i++)
        {
            var frameSource = CompileSources.Entry(source, FormattableString.Invariant($"frames[{i}]"));
            var dto = dtos[i];
            frames[i] = new AnimationFrame(
                AuthoringValues.Int(diagnostics, dto?.X, frameSource, "x"),
                AuthoringValues.Int(diagnostics, dto?.Y, frameSource, "y"),
                AuthoringValues.Int(diagnostics, dto?.Width, frameSource, "width"),
                AuthoringValues.Int(diagnostics, dto?.Height, frameSource, "height"),
                AuthoringValues.Int(diagnostics, dto?.DurationTicks, frameSource, "durationTicks"));
        }

        return [.. frames];
    }

    private static ImmutableArray<int> MapFontSizes(
        FontDto? font,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (font?.Sizes is not { Count: > 0 } sizes)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.FontInvalid,
                "A font asset requires at least one pixel size.",
                source,
                "Add a 'font.sizes' array such as [16, 24].");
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
                    "Use a pixel size between 1 and 512.");
                size = 16;
            }

            ordered[i] = size;
        }

        Array.Sort(ordered);
        return [.. ordered.Distinct()];
    }

    private static ImmutableArray<int> MapFontCodepoints(
        FontDto? font,
        string source,
        CompileDiagnosticBag diagnostics)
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
                        "Use the U+XXXX form, for example U+00E9.");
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
                        "Use the U+XXXX-U+YYYY form with an ascending range.");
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

        if (!int.TryParse(digits, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var value))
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

    /// <summary>Reads and parses the manifest file.</summary>
    private static AssetManifestDocumentDto? ReadManifest(string path, CompileDiagnosticBag diagnostics)
    {
        var source = CompileSources.Document(ManifestFileName);
        try
        {
            var bytes = File.ReadAllBytes(path);
            return System.Text.Json.JsonSerializer.Deserialize(
                bytes,
                (JsonTypeInfo<AssetManifestDocumentDto>)AuthoringJsonContext.Default.GetTypeInfo(
                    typeof(AssetManifestDocumentDto))!);
        }
        catch (System.Text.Json.JsonException exception)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MalformedJson,
                FormattableString.Invariant($"The asset manifest is not valid JSON: {exception.Message}"),
                source,
                "Correct the JSON syntax and recompile.");
            return null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.ReadFailed,
                FormattableString.Invariant($"The asset manifest cannot be read: {exception.Message}"),
                source,
                "Check the file permissions and recompile.");
            return null;
        }
    }
}
