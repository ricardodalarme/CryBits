using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using static CryBits.Content.Pipeline.ContentReferences;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>Finds references to definitions, maps, assets and localization keys in a snapshot.</summary>
internal static class ContentReferenceFinder
{
    public static IReadOnlyList<ReferenceUsage> FindUses(
        ContentSnapshot snapshot,
        IEnumerable<ContentType> moduleTypes,
        string kind,
        string target
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        var references = new List<ReferenceUsage>();

        if (ContentType.Find(kind, moduleTypes) is { } type)
        {
            if (
                type.RecordType == typeof(StatDefinition)
                && (!Guid.TryParse(target, out var statId) || statId == Guid.Empty)
            )
            {
                if (string.IsNullOrWhiteSpace(target) || target.Length > StatDefinition.MaxCount * 32)
                {
                    throw new ContentToolException(
                        "content.stat.invalid-key",
                        "A stat target must be a UUID or a stat key such as 'luck'."
                    );
                }

                var key = target.Trim();
                foreach (var root in Roots(snapshot))
                {
                    Walk(root, value => MatchesStatKey(value, key), references);
                }

                foreach (var definition in snapshot.Definitions.Stats.Items)
                {
                    if (FormulaNames(definition.Formula, key))
                    {
                        references.Add(
                            new ReferenceUsage(
                                FormattableString.Invariant($"stat/{definition.Id.Value:D}.formula"),
                                "stat",
                                definition.Id.Value.ToString("D")
                            )
                        );
                    }
                }
            }
            else
            {
                var id = ParseTargetId(kind, target);
                var targetType = type.RecordType;
                foreach (var root in Roots(snapshot))
                {
                    Walk(root, value => MatchesContentId(value, targetType, id), references);
                }
            }
        }
        else if (IsKind(kind, "map", "maps"))
        {
            var id = ParseTargetId(kind, target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, value => MatchesStructId<MapId>(value, id), references);
            }
        }
        else if (IsKind(kind, "asset", "assets"))
        {
            var id = ParseTargetId(kind, target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, value => MatchesStructId<AssetId>(value, id), references);
            }
        }
        else if (IsKind(kind, "localization", "localizations", "text", "key"))
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new ContentToolException(
                    "content.localization.invalid-key",
                    "A localization key must be non-empty."
                );
            }

            var key = new LocalizationKey(target);
            foreach (var root in Roots(snapshot))
            {
                Walk(root, value => value is LocalizationKey candidate && candidate == key, references);
            }
        }
        else
        {
            throw new ContentToolException(
                "content.kind.unknown",
                FormattableString.Invariant(
                    $"'{kind}' is not a reference kind. Use a definition kind, map, asset, or localization."
                )
            );
        }

        return references
            .GroupBy(static usage => usage.Source, StringComparer.Ordinal)
            .Select(static group => group.First())
            .OrderBy(static usage => usage.Source, StringComparer.Ordinal)
            .ToArray();
    }

    private static Guid ParseTargetId(string kind, string target)
    {
        if (!Guid.TryParse(target, out var id) || id == Guid.Empty)
        {
            throw new ContentToolException(
                "content.id.invalid",
                FormattableString.Invariant($"'{target}' is not a non-empty UUID for kind '{kind}'.")
            );
        }

        return id;
    }

    private static bool IsKind(string value, params string[] names)
    {
        foreach (var name in names)
        {
            if (string.Equals(value, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesStatKey(object value, string key) =>
        value is StatModifier modifier && string.Equals(modifier.StatKey, key, StringComparison.Ordinal);

    private static bool FormulaNames(string? formula, string key) =>
        formula is not null
        && StatFormula.TryValidate(formula, out var identifiers, out _)
        && identifiers.Contains(key);
}
