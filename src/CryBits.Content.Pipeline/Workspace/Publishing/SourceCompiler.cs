using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Workspace.Publishing;

/// <summary>The outcome of compiling authored content.</summary>
/// <param name="Success">Whether the bundle was written.</param>
/// <param name="SchemaHash">The schema identity needed to read the bundle.</param>
/// <param name="Diagnostics">The problems found.</param>
public sealed record SourceCompilation(bool Success, ContentHash SchemaHash, ImmutableArray<Diagnostic> Diagnostics);

/// <summary>Compiles authored content for callers that do not depend on the compiler itself.</summary>
public static class SourceCompiler
{
    /// <summary>Compiles the content under a root into a bundle at <paramref name="outputPath"/>.</summary>
    /// <param name="authoringRoot">The folder that holds rules.json and the authoring folders.</param>
    /// <param name="assetRoot">The folder that holds the source assets.</param>
    /// <param name="outputPath">The bundle path to write.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <remarks>Warnings do not block, so unfinished content can still be opened and fixed.</remarks>
    public static SourceCompilation Compile(
        string authoringRoot,
        string assetRoot,
        string outputPath,
        ContentVocabulary? effects = null
    )
    {
        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                authoringRoot,
                assetRoot,
                ContentRevision.New(),
                ContentSchemaVersion.Current,
                Strict: false,
                outputPath,
                effects
            )
        );
        return new SourceCompilation(result.Success, result.SchemaHash, result.Diagnostics);
    }
}
