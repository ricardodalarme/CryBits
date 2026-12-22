using System.Collections.Generic;
using System.Collections.Immutable;
using CryBits.Core.Hashing;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Tests;

/// <summary>Symbol references used by every in-memory compilation in the tests.</summary>
internal static class MetadataReferences
{
    internal static readonly ImmutableArray<MetadataReference> All = Create();

    private static ImmutableArray<MetadataReference> Create()
    {
        var paths = new SortedSet<string>(System.StringComparer.Ordinal);

        string trustedAssemblies = (string?)System.AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new System.InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is not available.");
        foreach (string path in trustedAssemblies.Split(System.IO.Path.PathSeparator))
        {
            if (!path.EndsWith(".dll", System.StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path))
            {
                continue;
            }

            paths.Add(path);
        }

        paths.Add(typeof(ContentHash).Assembly.Location);

        var references = ImmutableArray.CreateBuilder<MetadataReference>(paths.Count);
        foreach (string path in paths)
        {
            references.Add(MetadataReference.CreateFromFile(path));
        }

        return references.ToImmutable();
    }
}
