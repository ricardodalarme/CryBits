namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// A single lexing, parsing, or validation finding. Diagnostics are immutable and
/// carry a stable code that tooling and tests may match on.
/// </summary>
public sealed class SchemaDiagnostic
{
    /// <summary>Initializes a new diagnostic.</summary>
    /// <param name="code">Stable machine-readable code, for example <c>schema.parse.expected_token</c>.</param>
    /// <param name="severity">Severity of the finding.</param>
    /// <param name="message">Human-readable description.</param>
    /// <param name="span">Source location of the finding.</param>
    public SchemaDiagnostic(string code, SchemaSeverity severity, string message, SourceSpan span)
    {
        Code = code ?? throw new System.ArgumentNullException(nameof(code));
        Severity = severity;
        Message = message ?? throw new System.ArgumentNullException(nameof(message));
        Span = span;
    }

    /// <summary>Stable machine-readable code, for example <c>schema.parse.expected_token</c>.</summary>
    public string Code { get; }

    /// <summary>Severity of the finding.</summary>
    public SchemaSeverity Severity { get; }

    /// <summary>Human-readable description.</summary>
    public string Message { get; }

    /// <summary>Source location of the finding.</summary>
    public SourceSpan Span { get; }

    /// <summary>Returns a deterministic <c>code(line:column): message</c> representation.</summary>
    /// <returns>A diagnostic-friendly string.</returns>
    public override string ToString()
    {
        return Code + "(" + Span + "): " + Message;
    }
}
