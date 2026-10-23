using System.Collections.Generic;
using System.Collections.Immutable;
using CryBits.CodeGen.Generation;
using CryBits.Protocol.Schema;
using CryBits.Protocol.Schema.Model;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen;

/// <summary>
/// The Roslyn incremental source generator that turns <c>.cbs</c> additional files
/// into the protocol wire types, stable message ids, codecs, and dispatch table.
/// </summary>
/// <remarks>
/// The generator only reads additional files. It never touches the file system,
/// the clock, or culture-sensitive formatting, so identical inputs always produce
/// identical sources. It depends on <c>CBG001</c> schema diagnostics forwarded from
/// <see cref="SchemaFrontend"/>.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class ProtocolGenerator : IIncrementalGenerator
{
    private const string HintName = "Protocol.Generated.g.cs";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValueProvider<ImmutableArray<SchemaSourceFile>> schemas =
            context.AdditionalTextsProvider
                .Where(static file => SchemaSourceFile.IsSchemaPath(file.Path))
                .Select(static (file, token) => new SchemaSourceFile(file.Path, file.GetText(token)?.ToString() ?? string.Empty))
                .Collect();

        context.RegisterSourceOutput(schemas, static (production, files) => Execute(production, files));
    }

    private static void Execute(SourceProductionContext context, ImmutableArray<SchemaSourceFile> files)
    {
        if (files.IsDefaultOrEmpty)
        {
            return;
        }

        List<SchemaSourceFile> ordered = new List<SchemaSourceFile>(files);
        ordered.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));

        bool valid = true;
        for (int i = 0; i < ordered.Count; i++)
        {
            SchemaCompileResult result = SchemaFrontend.Compile(ordered[i].Text);
            if (!result.IsValid || result.Document is null)
            {
                valid = false;
            }

            ReportSchemaDiagnostics(context, ordered[i], result.Diagnostics);
        }

        if (!valid)
        {
            // A partial protocol cannot be hashed or emitted: the schema hash and the
            // message id table would describe a document the compiler never saw.
            return;
        }

        _ = HintName;
    }

    private static void ReportSchemaDiagnostics(
        SourceProductionContext context,
        SchemaSourceFile file,
        IReadOnlyList<SchemaDiagnostic> diagnostics)
    {
        for (int i = 0; i < diagnostics.Count; i++)
        {
            SchemaDiagnostic diagnostic = diagnostics[i];
            Location location = DiagnosticLocations.FromSpan(file, diagnostic.Span);
            string message = diagnostic.Code + ": " + diagnostic.Message;
            context.ReportDiagnostic(Diagnostic.Create(
                ProtocolDiagnostics.InvalidSchema,
                location,
                diagnostic.Severity == SchemaSeverity.Warning ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error,
                message));
        }
    }
}
