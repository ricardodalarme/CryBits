using System.Collections.Immutable;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// The outcome of one script compile.
/// </summary>
/// <remarks>
/// The compiled assembly is returned as bytes only. The compiler never loads it into the process;
/// loading is the caller's explicit decision (scripts load at server startup). A failed compile has
/// no assembly bytes and always carries at least one error diagnostic. Results are created by the
/// compiler so the diagnostics and assembly bytes cannot be left at their default values.
/// </remarks>
public sealed record ScriptCompilationResult
{
    internal ScriptCompilationResult(
        bool success,
        ImmutableArray<byte> assemblyBytes,
        ImmutableArray<ScriptDiagnostic> diagnostics,
        bool fromCache
    )
    {
        if (assemblyBytes.IsDefault)
        {
            throw new ArgumentException(
                "A script compilation result must carry an assembly byte array.",
                nameof(assemblyBytes)
            );
        }

        if (diagnostics.IsDefault)
        {
            throw new ArgumentException("A script compilation result must carry its diagnostics.", nameof(diagnostics));
        }

        Success = success;
        AssemblyBytes = assemblyBytes;
        Diagnostics = diagnostics;
        FromCache = fromCache;
    }

    /// <summary>Whether the scripts compiled with no error.</summary>
    public bool Success { get; }

    /// <summary>
    /// The emitted assembly image, or the empty array when compilation failed.
    /// </summary>
    public ImmutableArray<byte> AssemblyBytes { get; }

    /// <summary>
    /// Every diagnostic, ordered by file, line, column, code, and message. An error from the compiler
    /// or from the approved-API policy blocks emission.
    /// </summary>
    public ImmutableArray<ScriptDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Whether this result was reused from the previous compile of the identical request. A cached
    /// result still carries the same bytes and diagnostics.
    /// </summary>
    public bool FromCache { get; }

    /// <summary>Returns <see langword="true"/> when at least one diagnostic is an error.</summary>
    public bool HasErrors => Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    internal ScriptCompilationResult WithFromCache() => new(Success, AssemblyBytes, Diagnostics, true);
}
