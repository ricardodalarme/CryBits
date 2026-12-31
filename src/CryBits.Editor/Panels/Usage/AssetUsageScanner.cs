using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Usage;

/// <summary>One document reference to one asset.</summary>
/// <param name="Asset">The referenced asset.</param>
/// <param name="Kind">What holds it: a content type name such as <c>item</c>, or <c>map</c>.</param>
/// <param name="Field">The field that holds it, such as <c>icon</c> or <c>assetPalette[0]</c>.</param>
/// <param name="Path">The referencing document.</param>
public sealed record AssetUsage(AssetId Asset, string Kind, string Field, DocumentPath Path)
{
    /// <summary>A human-readable detail.</summary>
    public string Description => FormattableString.Invariant($"{Kind} {Field}");
}

/// <summary>
/// An immutable index of which draft documents reference which assets.
/// </summary>
/// <remarks>
/// <para>
/// The scan reads the draft snapshot, never the live catalogs, so it describes exactly the content the
/// author is about to publish. It finds every <see cref="AssetId"/> of every definition and map with
/// <see cref="ContentWalk"/>.
/// </para>
/// <para>
/// UI documents are opaque payload bytes in the workspace model, so their asset references cannot be
/// discovered until W9-D introduces a typed HUD document. The index therefore cannot claim a HUD
/// reference; the lane report records that gap instead of guessing at encoded bytes.
/// </para>
/// </remarks>
public sealed class AssetUsageIndex
{
    private readonly ImmutableDictionary<AssetId, ImmutableArray<AssetUsage>> _byAsset;

    private AssetUsageIndex(ImmutableArray<AssetUsage> all)
    {
        All = all;
        var builder = ImmutableDictionary.CreateBuilder<AssetId, ImmutableArray<AssetUsage>>();
        foreach (var group in all.GroupBy(static usage => usage.Asset))
        {
            builder.Add(group.Key, [.. group]);
        }

        _byAsset = builder.ToImmutable();
    }

    /// <summary>Every reference in stable asset, document, and kind order.</summary>
    public ImmutableArray<AssetUsage> All { get; }

    /// <summary>Scans a draft snapshot.</summary>
    /// <param name="snapshot">The draft snapshot to scan.</param>
    /// <returns>The usage index.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public static AssetUsageIndex Build(ContentSnapshot snapshot)
    {
        var usages = ImmutableArray.CreateBuilder<AssetUsage>();
        foreach (var catalog in snapshot.Definitions.Catalogs)
        {
            var type = ContentType.Of(catalog.DefinitionType);
            foreach (var definition in catalog.Definitions)
            {
                Scan(usages, definition, type.Name, DocumentPath.Definition(type, type.IdOf(definition)));
            }
        }

        foreach (var map in snapshot.Maps.Items)
        {
            Scan(usages, map.Definition, "map", DocumentPath.Map(map.Definition.Id));
        }

        return new AssetUsageIndex(
            usages
                .ToImmutable()
                .Sort(
                    static (left, right) =>
                    {
                        var result = left.Asset.CompareTo(right.Asset);
                        if (result != 0)
                        {
                            return result;
                        }

                        result = left.Path.CompareTo(right.Path);
                        return result != 0 ? result : string.CompareOrdinal(left.Field, right.Field);
                    }
                )
        );
    }

    /// <summary>Returns the references to one asset, in stable order.</summary>
    /// <param name="asset">The asset identity.</param>
    /// <returns>The references, or an empty array when nothing references the asset.</returns>
    public ImmutableArray<AssetUsage> UsageFor(AssetId asset) =>
        _byAsset.TryGetValue(asset, out var usages) ? usages : [];

    /// <summary>Returns <see langword="true"/> when at least one document references the asset.</summary>
    /// <param name="asset">The asset identity.</param>
    public bool IsReferenced(AssetId asset) => _byAsset.ContainsKey(asset);

    private static void Scan(ImmutableArray<AssetUsage>.Builder usages, object root, string kind, DocumentPath path)
    {
        foreach (var (field, asset, _) in ContentWalk.Find<AssetId>(root))
        {
            if (!asset.IsEmpty)
            {
                usages.Add(new AssetUsage(asset, kind, field, path));
            }
        }
    }
}

/// <summary>The outcome of an asset removal policy check.</summary>
/// <param name="CanRemove">Whether the manifest may drop the asset now.</param>
/// <param name="IsReferenced">Whether a draft document references the asset.</param>
/// <param name="Message">The explanation shown to the author.</param>
public sealed record AssetRemovalDecision(bool CanRemove, bool IsReferenced, string Message);

/// <summary>
/// The asset removal policy.
/// </summary>
/// <remarks>
/// <para>
/// A referenced asset is never removable: the map palettes, definitions, and environment settings that
/// name it would be left dangling. The policy returns the exact referencing documents so the author can
/// fix them first.
/// </para>
/// </remarks>
public static class AssetRemovalPolicy
{
    /// <summary>Maximum number of referencing documents named in the message.</summary>
    public const int MaximumNamedReferences = 5;

    /// <summary>Evaluates whether an asset may be removed from the manifest.</summary>
    /// <param name="asset">The asset identity.</param>
    /// <param name="index">The draft usage index.</param>
    /// <param name="describe">How to name one reference to an author; the document path when not given.</param>
    /// <returns>The policy decision.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="index"/> is <see langword="null"/>.</exception>
    public static AssetRemovalDecision Evaluate(
        AssetId asset,
        AssetUsageIndex index,
        Func<AssetUsage, string>? describe = null
    )
    {
        if (asset.IsEmpty)
        {
            return new AssetRemovalDecision(false, false, "An empty asset identity is not a removable manifest entry.");
        }

        var usages = index.UsageFor(asset);
        if (usages.Length == 0)
        {
            return new AssetRemovalDecision(true, false, "Nothing uses this file.");
        }

        var names = usages
            .Select(describe ?? (static usage => FormattableString.Invariant($"{usage.Path} ({usage.Description})")))
            .Take(MaximumNamedReferences)
            .ToArray();
        var remainder = usages.Length - names.Length;
        var detail =
            remainder > 0
                ? FormattableString.Invariant($"{string.Join(", ", names)}, and {remainder} more")
                : string.Join(", ", names);

        return new AssetRemovalDecision(
            false,
            true,
            FormattableString.Invariant(
                $"The asset is referenced by {usages.Length} place(s): {detail}. Removing a referenced asset is blocked; update those references first."
            )
        );
    }
}
