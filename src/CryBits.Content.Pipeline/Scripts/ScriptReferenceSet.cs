using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// The fixed set of .NET reference assemblies scripts compile against.
/// </summary>
/// <remarks>
/// <para>
/// <c>Basic.Reference.Assemblies</c> was checked again for this ticket: the latest package
/// (1.8.15) ships reference sets up to <c>net10.0</c> and has no .NET 11 set. Rather than depend on
/// the machine's SDK or shared runtime, the engine embeds the framework reference assemblies from
/// the build machine's targeting pack (see the <c>EmbedScriptReferenceAssemblies</c> target in
/// <c>CryBits.Content.Pipeline.csproj</c>) and reads them from its own manifest resources. The set
/// is therefore fixed per built engine: the same build inputs produce the same images, while a
/// different targeting pack version produces a different build.
/// </para>
/// <para>
/// A set is immutable and ordered by name. <see cref="LoadEmbedded"/> caches the embedded set so
/// creating another <see cref="ScriptCompiler"/> does not copy every resource again. The compiler
/// creates one Roslyn <see cref="MetadataReference"/> per image and keeps it for its lifetime, so
/// reference metadata setup happens once per compiler rather than once per compile.
/// </para>
/// <para>
/// Roslyn is not trim- or Native-AOT-safe; hosts that load scripts cannot use Native AOT
/// (ADR-074).
/// </para>
/// </remarks>
public sealed class ScriptReferenceSet
{
    private const string ResourcePrefix = "CryBits.ScriptReferences.";
    private const string CoreReferenceName = "System.Runtime.dll";
    private const string DisallowedDynamicReference = "Microsoft.CSharp";

    private static readonly Lazy<ScriptReferenceSet> Embedded = new(
        LoadEmbeddedCore,
        LazyThreadSafetyMode.ExecutionAndPublication
    );

    /// <summary>An empty set. A compiler with no reference assemblies fails with a clear diagnostic.</summary>
    public static ScriptReferenceSet Empty { get; } = new([]);

    /// <summary>Creates a set from the supplied assemblies, ordered by name.</summary>
    /// <param name="assemblies">The reference assemblies.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="assemblies"/> is the default array value, or it contains
    /// <c>Microsoft.CSharp.dll</c>.
    /// </exception>
    public ScriptReferenceSet(ImmutableArray<ScriptReferenceAssembly> assemblies)
    {
        if (assemblies.IsDefault)
        {
            throw new ArgumentException(
                "A script reference set must not use a default immutable array.",
                nameof(assemblies)
            );
        }

        var ordered = new ScriptReferenceAssembly[assemblies.Length];
        assemblies.CopyTo(ordered);
        foreach (var assembly in ordered)
        {
            if (assembly is not null && IsDisallowedDynamicReference(assembly.Name))
            {
                throw new ArgumentException(
                    "Microsoft.CSharp is not part of the script reference set; dynamic binding is not allowed in scripts.",
                    nameof(assemblies)
                );
            }
        }

        Array.Sort(ordered, static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        Assemblies = ImmutableArray.Create(ordered);
    }

    /// <summary>The reference assemblies ordered by name.</summary>
    public ImmutableArray<ScriptReferenceAssembly> Assemblies { get; }

    /// <summary>Returns <see langword="true"/> when the set has no reference assemblies.</summary>
    public bool IsEmpty => Assemblies.IsEmpty;

    /// <summary>
    /// Loads the reference assemblies embedded in the engine assembly. The embedded set is loaded
    /// once and shared by every compiler.
    /// </summary>
    /// <returns>The embedded reference set.</returns>
    /// <exception cref="InvalidOperationException">
    /// The embedded resources are missing or do not include <c>System.Runtime.dll</c>. This means the
    /// engine was built without its targeting-pack resources.
    /// </exception>
    public static ScriptReferenceSet LoadEmbedded() => Embedded.Value;

    /// <summary>
    /// Loads the framework reference assemblies from a directory, such as the <c>ref/net11.0</c>
    /// folder of the .NET targeting pack.
    /// </summary>
    /// <param name="directory">The directory that holds the reference assemblies.</param>
    /// <returns>The reference set found in the directory; empty when no matching assemblies are present.</returns>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is blank.</exception>
    /// <exception cref="DirectoryNotFoundException">The directory does not exist.</exception>
    public static ScriptReferenceSet FromDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"The script reference directory '{directory}' does not exist.");
        }

        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.dll"))
        {
            var name = Path.GetFileName(file);
            if (IsDisallowedDynamicReference(name))
            {
                continue;
            }

            if (
                name.StartsWith("System", StringComparison.Ordinal)
                || string.Equals(name, "mscorlib.dll", StringComparison.Ordinal)
                || string.Equals(name, "netstandard.dll", StringComparison.Ordinal)
            )
            {
                files.Add(file);
            }
        }

        files.Sort(static (left, right) => string.CompareOrdinal(left, right));
        var builder = ImmutableArray.CreateBuilder<ScriptReferenceAssembly>(files.Count);
        foreach (var file in files)
        {
            builder.Add(ScriptReferenceAssembly.FromFile(file));
        }

        return new ScriptReferenceSet(builder.ToImmutable());
    }

    private static ScriptReferenceSet LoadEmbeddedCore()
    {
        var assembly = typeof(ScriptReferenceSet).Assembly;
        var builder = ImmutableArray.CreateBuilder<ScriptReferenceAssembly>();

        foreach (var resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var name = resource[ResourcePrefix.Length..];
            if (IsDisallowedDynamicReference(name))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException(
                    $"The script reference resource '{resource}' could not be opened. Rebuild CryBits.Content.Pipeline."
                );

            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            builder.Add(new ScriptReferenceAssembly(name, ImmutableArray.Create(buffer.ToArray())));
        }

        var set = new ScriptReferenceSet(builder.ToImmutable());
        var missing = set.MissingCoreReference();
        if (missing is not null)
        {
            throw new InvalidOperationException(
                $"The embedded script reference assemblies are incomplete: {missing} is missing. Rebuild CryBits.Content.Pipeline with the .NET targeting pack available."
            );
        }

        return set;
    }

    private static bool IsDisallowedDynamicReference(string name)
    {
        var withoutExtension = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        return string.Equals(withoutExtension, DisallowedDynamicReference, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns the missing core reference name, or <see langword="null"/> when present.</summary>
    internal string? MissingCoreReference()
    {
        if (Assemblies.IsEmpty)
        {
            return "the reference set is empty";
        }

        foreach (var assembly in Assemblies)
        {
            if (string.Equals(assembly.Name, CoreReferenceName, StringComparison.Ordinal))
            {
                return null;
            }
        }

        return CoreReferenceName;
    }

    /// <summary>Creates the Roslyn metadata references for this set.</summary>
    /// <returns>The metadata references in name order.</returns>
    internal ImmutableArray<MetadataReference> CreateMetadataReferences()
    {
        var builder = ImmutableArray.CreateBuilder<MetadataReference>(Assemblies.Length);
        foreach (var assembly in Assemblies)
        {
            builder.Add(MetadataReference.CreateFromImage(assembly.Image));
        }

        return builder.ToImmutable();
    }
}
