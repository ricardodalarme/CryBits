namespace CryBits.Core.Diagnostics;

/// <summary>
/// One validation or tooling message with a stable code and a severity.
/// </summary>
/// <remarks>
/// Diagnostics are produced by content validation, editors, and startup checks. <see cref="Code"/> is a
/// stable identifier, while <see cref="Message"/> is human-readable and may be reworded.
/// </remarks>
/// <param name="Code">The stable diagnostic code.</param>
/// <param name="Severity">The severity of the condition.</param>
/// <param name="Message">The human-readable description.</param>
/// <param name="Source">An optional source such as a file, definition id, or asset id.</param>
public readonly record struct Diagnostic(
    string Code,
    DiagnosticSeverity Severity,
    string Message,
    string? Source = null
);
