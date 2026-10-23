namespace CryBits.Core.Diagnostics;

/// <summary>
/// The importance of a <see cref="Diagnostic"/>.
/// </summary>
/// <remarks>
/// The numeric values are part of the content/tooling contract and must never be renumbered.
/// </remarks>
public enum DiagnosticSeverity
{
    /// <summary>Informational output that never blocks a publish or a build.</summary>
    Info = 0,

    /// <summary>A suspicious condition that should be reviewed but does not block.</summary>
    Warning = 1,

    /// <summary>An invalid condition that blocks a publish or a build.</summary>
    Error = 2,
}
