using CryBits.Core.Diagnostics;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// The outcome of one script compile.
/// </summary>
/// <remarks>
/// The compiled assembly is returned as bytes only. The compiler never loads it into the process;
/// loading is the caller's explicit decision (scripts load at server startup). A failed compile has
/// no assembly bytes and always carries at least one error diagnostic.
/// </remarks>
/// <param name="Success">Whether the scripts compiled with no error.</param>
/// <param name="AssemblyBytes">
/// The emitted assembly image, or the empty array when compilation failed.
/// </param>
/// <param name="Diagnostics">
/// Every diagnostic, ordered by file, line, column, code, and message. An error from the compiler
/// or from the approved-API policy blocks emission.
/// </param>
/// <param name="FromCache">
/// Whether this result was reused from the previous compile of the identical request. A cached
/// result still carries the same bytes and diagnostics.
/// </param>
public sealed record ScriptCompilationResult(
    bool Success,
    ImmutableArray<byte> AssemblyBytes,
    ImmutableArray<ScriptDiagnostic> Diagnostics,
    bool FromCache)
{
    /// <summary>Returns <see langword="true"/> when at least one diagnostic is an error.</summary>
    public bool HasErrors => Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
