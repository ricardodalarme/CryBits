using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// The stable diagnostic codes reported when scripts are checked or compiled.
/// </summary>
/// <remarks>
/// <para>
/// Policy, source-loading, and reference diagnostics use the <c>content.script.&lt;rule&gt;</c>
/// shape. Ordinary C# compiler diagnostics keep the language's own <c>CSxxxx</c> identifier as
/// their code, because the message is produced by Roslyn and already names the rule.
/// </para>
/// <para>
/// The text is part of the editor and command line contract once published; only the
/// human-readable message may be reworded.
/// </para>
/// </remarks>
public static class ScriptDiagnosticCodes
{
    /// <summary>No script source was supplied for a compile.</summary>
    public const string NoSources = "content.script.no-sources";

    /// <summary>The scripts directory does not exist or cannot be read.</summary>
    public const string SourceMissing = "content.script.source-missing";

    /// <summary>A script file exists but cannot be read.</summary>
    public const string SourceUnreadable = "content.script.source-unreadable";

    /// <summary>A script source is malformed or has no usable path.</summary>
    public const string InvalidSource = "content.script.invalid-source";

    /// <summary>Two script sources share the same normalized path.</summary>
    public const string DuplicateSource = "content.script.duplicate-source";

    /// <summary>The script reference assemblies are missing or incomplete.</summary>
    public const string ReferenceMissing = "content.script.reference-missing";

    /// <summary>A reference assembly image is missing or unusable.</summary>
    public const string InvalidReference = "content.script.invalid-reference";

    /// <summary>The compile request itself is missing required information.</summary>
    public const string InvalidRequest = "content.script.invalid-request";

    /// <summary>Roslyn reported failure without a located compiler diagnostic.</summary>
    public const string CompilationFailed = "content.script.compilation-failed";

    /// <summary>The script uses a file system API. Scripts cannot touch files.</summary>
    public const string BlockedFiles = "content.script.blocked.files";

    /// <summary>The script uses a network API. Scripts cannot open connections.</summary>
    public const string BlockedNetwork = "content.script.blocked.network";

    /// <summary>The script uses a process API. Scripts cannot start or inspect processes.</summary>
    public const string BlockedProcesses = "content.script.blocked.processes";

    /// <summary>The script uses reflection or native interop.</summary>
    public const string BlockedReflection = "content.script.blocked.reflection";

    /// <summary>The script uses threads, tasks, or timers.</summary>
    public const string BlockedThreads = "content.script.blocked.threads";

    /// <summary>The script reads the wall clock or a timer.</summary>
    public const string BlockedTime = "content.script.blocked.time";

    /// <summary>The script uses a nondeterministic random or hash API.</summary>
    public const string BlockedRandom = "content.script.blocked.random";

    /// <summary>The script uses a floating-point or decimal numeric type.</summary>
    public const string BlockedFloatingPoint = "content.script.blocked.floating-point";

    /// <summary>The script uses an API outside the approved script API and .NET subset.</summary>
    public const string BlockedUnapprovedApi = "content.script.blocked.unapproved";

    /// <summary>The script uses dynamic binding.</summary>
    public const string BlockedDynamic = "content.script.blocked.dynamic";
}

/// <summary>
/// One problem found while loading, checking, or compiling scripts.
/// </summary>
/// <remarks>
/// Every problem carries the same information a person needs to fix it: the script file, the
/// one-based line and column, a human-readable message, and, where the compiler or the policy can
/// determine one, a suggested replacement. The suggestion is a separate field so an editor can
/// show it as a quick fix instead of parsing the message text.
/// </remarks>
/// <param name="Code">
/// The stable diagnostic code. Compiler diagnostics use the Roslyn identifier (<c>CS1061</c>);
/// policy and loading diagnostics use a <see cref="ScriptDiagnosticCodes"/> value.
/// </param>
/// <param name="Severity">The severity of the condition.</param>
/// <param name="FilePath">The script path the problem belongs to, or the empty string when it has no location.</param>
/// <param name="Line">The one-based line number, or zero when the problem has no location.</param>
/// <param name="Column">The one-based column number, or zero when the problem has no location.</param>
/// <param name="Message">The human-readable description of the problem.</param>
/// <param name="Suggestion">A suggested fix, or <see langword="null"/> when none is known.</param>
public readonly record struct ScriptDiagnostic(
    string Code,
    DiagnosticSeverity Severity,
    string FilePath,
    int Line,
    int Column,
    string Message,
    string? Suggestion = null
);
