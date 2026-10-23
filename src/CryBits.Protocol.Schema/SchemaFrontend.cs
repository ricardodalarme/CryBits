using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;
using CryBits.Protocol.Schema.Validation;
using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema;

/// <summary>
/// The single entry point for turning schema source text into a usable document.
/// Parsing and semantic validation are both required: a document is returned only
/// when both stages report no errors.
/// </summary>
/// <remarks>
/// Consumers such as the protocol source generator must call this instead of
/// calling the parser and validator separately, so a syntactically valid but
/// semantically invalid schema can never be canonicalized or hashed.
/// </remarks>
public static class SchemaFrontend
{
    /// <summary>Parses and validates schema source text.</summary>
    /// <param name="text">Schema source text. LF and CRLF line endings are both supported.</param>
    /// <returns>
    /// A compiled document when both stages are clean; otherwise a result without a
    /// document plus every diagnostic in source order.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static SchemaCompileResult Compile(string text)
    {
        if (text is null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        var parsed = SchemaParser.Parse(text);
        if (!parsed.IsValid || parsed.Document is null)
        {
            return new SchemaCompileResult(null, parsed.Diagnostics);
        }

        var validated = SchemaValidator.Validate(parsed.Document);
        if (!validated.IsValid)
        {
            return new SchemaCompileResult(null, Merge(parsed.Diagnostics, validated.Diagnostics));
        }

        return new SchemaCompileResult(validated.Document, Merge(parsed.Diagnostics, validated.Diagnostics));
    }

    private static IReadOnlyList<SchemaDiagnostic> Merge(
        IReadOnlyList<SchemaDiagnostic> first,
        IReadOnlyList<SchemaDiagnostic> second)
    {
        var diagnostics = new List<SchemaDiagnostic>(first.Count + second.Count);
        for (int i = 0; i < first.Count; i++)
        {
            diagnostics.Add(first[i]);
        }

        for (int i = 0; i < second.Count; i++)
        {
            diagnostics.Add(second[i]);
        }

        SchemaDiagnosticOrder.Sort(diagnostics);
        return diagnostics;
    }
}
