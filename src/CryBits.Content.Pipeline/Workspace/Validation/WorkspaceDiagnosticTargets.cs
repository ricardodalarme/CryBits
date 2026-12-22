using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Globalization;

namespace CryBits.Content.Pipeline.Workspace.Validation;

/// <summary>
/// Maps a validation diagnostic source back to the workspace document it belongs to.
/// </summary>
/// <remarks>
/// Validation sources are stable text produced by <c>ContentValidator</c>: a definition kind and
/// identity, a map identity, a chunk coordinate, a rule group, or a localization key. Editors use this
/// resolver to jump from a diagnostic to the editable document, which is why the mapping lives beside
/// the workspace instead of in presentation code.
/// </remarks>
internal static class WorkspaceDiagnosticTargets
{
    /// <summary>Resolves one validation diagnostic to a document path.</summary>
    /// <param name="source">The <see cref="Diagnostic.Source"/> text, or <see langword="null"/>.</param>
    /// <param name="fallbackLocale">The locale used when the source names a bare localization key.</param>
    /// <param name="path">The resolved document path when the source is addressable.</param>
    /// <returns><see langword="true"/> when the source resolves to an editable document.</returns>
    internal static bool TryResolve(string? source, string fallbackLocale, out DocumentPath path)
    {
        path = default;

        if (string.IsNullOrWhiteSpace(source))
        {
            return false;
        }

        if (source.StartsWith("rules", StringComparison.Ordinal))
        {
            path = DocumentPath.Rules();
            return true;
        }

        if (source.StartsWith("map/", StringComparison.Ordinal))
        {
            return TryResolveMap(source, out path);
        }

        if (TryResolveDefinition(source, out path))
        {
            return true;
        }

        if (source.StartsWith("asset/", StringComparison.Ordinal) || source.Contains('/'))
        {
            return false;
        }

        path = DocumentPath.Localization(fallbackLocale, new LocalizationKey(source));
        return true;
    }

    private static bool TryResolveMap(string source, out DocumentPath path)
    {
        path = default;
        var parts = source.Split('/');
        if (parts.Length < 2 || !Guid.TryParse(parts[1], out var id))
        {
            return false;
        }

        var mapId = new MapId(id);
        if (parts.Length >= 4 && string.Equals(parts[2], "chunk", StringComparison.Ordinal))
        {
            var coordinates = parts[3].Split(',');
            if (coordinates.Length == 2 &&
                int.TryParse(coordinates[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) &&
                int.TryParse(coordinates[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
            {
                path = DocumentPath.Chunk(mapId, new ChunkCoord(x, y));
                return true;
            }

            return false;
        }

        path = DocumentPath.Map(mapId);
        return true;
    }

    private static bool TryResolveDefinition(string source, out DocumentPath path)
    {
        path = default;
        var parts = source.Split('/');
        if (parts.Length != 2 || !Guid.TryParse(parts[1], out var id))
        {
            return false;
        }

        var kind = parts[0] switch
        {
            "class" => DefinitionKind.Class,
            "item" => DefinitionKind.Item,
            "npc" => DefinitionKind.Npc,
            "shop" => DefinitionKind.Shop,
            "tileset" => DefinitionKind.Tileset,
            "dialogue" => DefinitionKind.Dialogue,
            "quest" => DefinitionKind.Quest,
            _ => DefinitionKind.None,
        };

        if (kind == DefinitionKind.None)
        {
            return false;
        }

        path = DocumentPath.ForDefinition(kind, id);
        return true;
    }
}
