using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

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
    /// <remarks>Warnings do not block, so unfinished content can still be opened and fixed.</remarks>
    public static SourceCompilation Compile(string authoringRoot, string assetRoot, string outputPath)
    {
        var result = ContentCompiler.Compile(new ContentCompileRequest(
            authoringRoot,
            assetRoot,
            ContentRevision.New(),
            ContentSchemaVersion.Current,
            Strict: false,
            outputPath));
        return new SourceCompilation(result.Success, result.SchemaHash, result.Diagnostics);
    }
}
