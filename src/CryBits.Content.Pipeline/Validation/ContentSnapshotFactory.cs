using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Validation;

/// <summary>The snapshot and compiled maps produced by one compile pass.</summary>
/// <param name="Snapshot">The immutable snapshot handed to content validation.</param>
/// <param name="Maps">The compiled maps with their encoded chunk payloads.</param>
internal sealed record SnapshotCompilation(
    ContentSnapshot Snapshot,
    ImmutableArray<CompiledMap> Maps);

/// <summary>
/// Builds the immutable <see cref="ContentSnapshot"/> the validator and the bundle writers consume.
/// </summary>
/// <remarks>
/// <para>
/// The factory is where authoring fragments become a published catalog: definitions are deduplicated
/// by typed identity, maps are compiled and deduplicated by map identity, and the asset catalog is
/// assembled from the compiled descriptors. A duplicate identity is reported with its typed source and
/// the first occurrence wins, because the catalogs themselves reject duplicates.
/// </para>
/// <para>
/// Nothing here invents a revision or a schema version: both are supplied by the caller, which owns
/// publication identity.
/// </para>
/// </remarks>
internal static class ContentSnapshotFactory
{
    /// <summary>Builds the snapshot.</summary>
    /// <param name="authoring">The loaded authoring workspace.</param>
    /// <param name="assets">The compiled asset descriptors.</param>
    /// <param name="revision">The publication revision.</param>
    /// <param name="schemaVersion">The content schema version.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The snapshot, or <see langword="null"/> when it cannot be constructed.</returns>
    internal static SnapshotCompilation? Build(
        LoadedAuthoring authoring,
        ImmutableArray<AssetDescriptor> assets,
        ContentRevision revision,
        ContentSchemaVersion schemaVersion,
        CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(authoring);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var definitions = DefinitionSet.Empty;
        foreach (var list in ContentType.BuiltIn)
        {
            definitions = list.With(definitions, Unique(list, authoring.Definitions[list], diagnostics));
        }

        var maps = new List<CompiledMap>(authoring.Maps.Length);
        var mapIds = new HashSet<MapId>();
        foreach (var draft in authoring.Maps)
        {
            var compiled = MapCompiler.Compile(draft, diagnostics);
            if (compiled is null)
            {
                continue;
            }

            if (!mapIds.Add(compiled.Content.Definition.Id))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"The map identity '{compiled.Content.Definition.Id.Value:D}' is authored twice."),
                    CompileSources.Map(compiled.Content.Definition.Id.Value),
                    "Keep one map document per map identity.");
                continue;
            }

            maps.Add(compiled);
        }

        try
        {
            var snapshot = new ContentSnapshot(
                revision,
                schemaVersion,
                definitions,
                new MapCatalog(maps.Select(static map => map.Content)),
                new AssetCatalog(assets),
                authoring.Rules,
                authoring.Localization);

            return new SnapshotCompilation(snapshot, [.. maps]);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                "The content snapshot cannot be constructed.",
                CompileSources.Document("definitions"),
                "Correct the duplicate or empty identity and recompile.");
            return null;
        }
    }

    private static List<object> Unique(ContentType list, IEnumerable<object> definitions, CompileDiagnosticBag diagnostics)
    {
        var unique = new List<object>();
        var seen = new HashSet<Guid>();
        foreach (var definition in definitions)
        {
            var id = list.IdOf(definition);
            if (!seen.Add(id))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateId,
                    FormattableString.Invariant($"Two entries of '{list.ListName}' share the identity '{id:D}'."),
                    FormattableString.Invariant($"{list.ListName}/{id:D}"),
                    "Keep one definition per identity.");
                continue;
            }

            unique.Add(definition);
        }

        return unique;
    }
}
