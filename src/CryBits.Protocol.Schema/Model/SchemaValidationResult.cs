using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>The result of validating a schema document.</summary>
public sealed class SchemaValidationResult
{
    /// <summary>Initializes a new validation result.</summary>
    /// <param name="document">The validated document.</param>
    /// <param name="diagnostics">Diagnostics ordered by source position, then by diagnostic code. The sequence is copied.</param>
    public SchemaValidationResult(SchemaDocument document, IReadOnlyList<SchemaDiagnostic> diagnostics)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        if (diagnostics is null)
        {
            throw new ArgumentNullException(nameof(diagnostics));
        }

        var copy = new SchemaDiagnostic[diagnostics.Count];
        for (int i = 0; i < diagnostics.Count; i++)
        {
            copy[i] = diagnostics[i];
        }

        Diagnostics = copy;
    }

    /// <summary>The validated document.</summary>
    public SchemaDocument Document { get; }

    /// <summary>Diagnostics ordered by source position, then by diagnostic code.</summary>
    public IReadOnlyList<SchemaDiagnostic> Diagnostics { get; }

    /// <summary>Returns whether validation produced no error diagnostics.</summary>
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
