namespace CryBits.Protocol.Schema.Model;

/// <summary>The severity of a schema diagnostic.</summary>
public enum SchemaSeverity
{
    /// <summary>The schema is malformed or violates a semantic rule and cannot be used.</summary>
    Error = 0,

    /// <summary>The schema is usable but suspicious.</summary>
    Warning = 1,
}
