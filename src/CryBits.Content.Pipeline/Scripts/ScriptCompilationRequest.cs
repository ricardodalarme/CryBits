using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// One request to compile script sources into a script assembly.
/// </summary>
/// <remarks>
/// The sources are matched against the engine's reference set and the additional references (such
/// as the game's script API assembly). Two requests with the same normalized sources, assembly
/// name, and reference images produce the same assembly bytes, independent of the order the caller
/// supplied the sources in.
/// </remarks>
/// <param name="Sources">The script source files. Paths are normalized and sorted before compiling.</param>
public sealed record ScriptCompilationRequest(ImmutableArray<ScriptSource> Sources)
{
    /// <summary>
    /// Additional assemblies the scripts may use, such as the script event API assembly. They are
    /// ordered by name and deduplicated by image content when compiling; two references with the
    /// same name and different images fail with an invalid-reference diagnostic.
    /// </summary>
    public ImmutableArray<ScriptReferenceAssembly> References { get; init; } = [];

    /// <summary>The assembly name given to the emitted script assembly.</summary>
    public string AssemblyName { get; init; } = "CryBits.Scripts";
}
