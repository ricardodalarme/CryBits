using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>The result of parsing a schema. A document is returned even when diagnostics were reported.</summary>
public sealed class SchemaParseResult
{
    /// <summary>Initializes a new parse result.</summary>
    /// <param name="document">Best-effort parsed document, or <see langword="null"/> when nothing could be parsed.</param>
    /// <param name="diagnostics">Diagnostics ordered by source position, then by diagnostic code. The sequence is copied.</param>
    public SchemaParseResult(SchemaDocument? document, IReadOnlyList<SchemaDiagnostic> diagnostics)
    {
        if (diagnostics is null)
        {
            throw new ArgumentNullException(nameof(diagnostics));
        }

        Document = document;
        var copy = new SchemaDiagnostic[diagnostics.Count];
        for (int i = 0; i < diagnostics.Count; i++)
        {
            copy[i] = diagnostics[i];
        }

        Diagnostics = copy;
    }

    /// <summary>Best-effort parsed document, or <see langword="null"/> when nothing could be parsed.</summary>
    public SchemaDocument? Document { get; }

    /// <summary>Diagnostics ordered by source position, then by diagnostic code.</summary>
    public IReadOnlyList<SchemaDiagnostic> Diagnostics { get; }

    /// <summary>Returns whether parsing produced no error diagnostics.</summary>
    public bool IsValid
    {
        get
        {
            for (int i = 0; i < Diagnostics.Count; i++)
            {
                if (Diagnostics[i].Severity == SchemaSeverity.Error)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
