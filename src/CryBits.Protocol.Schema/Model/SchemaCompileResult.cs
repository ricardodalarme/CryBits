using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// The result of a full schema frontend run: parsing followed by semantic
/// validation. A document is only present when both stages are clean.
/// </summary>
public sealed class SchemaCompileResult
{
    /// <summary>Initializes a new compile result.</summary>
    /// <param name="document">The compiled document, or <see langword="null"/> when the schema is invalid.</param>
    /// <param name="diagnostics">Diagnostics in source order. The sequence is copied.</param>
    public SchemaCompileResult(SchemaDocument? document, IReadOnlyList<SchemaDiagnostic> diagnostics)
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

    /// <summary>
    /// The compiled document, or <see langword="null"/> when parsing or validation
    /// reported an error.
    /// </summary>
    public SchemaDocument? Document { get; }

    /// <summary>Every diagnostic found, ordered by source position and then by code.</summary>
    public IReadOnlyList<SchemaDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Returns whether a document was produced and no error diagnostics were
    /// reported. Use <see cref="Document"/> as the compilation product.
    /// </summary>
    public bool IsValid
    {
        get
        {
            if (Document is null)
            {
                return false;
            }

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
