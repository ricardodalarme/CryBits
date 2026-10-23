using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using CryBits.CodeGen.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace CryBits.CodeGen;

/// <summary>
/// The Roslyn incremental source generator that turns <c>.cbs</c> additional files
/// into the protocol wire types, stable message ids, codecs, and dispatch table.
/// </summary>
/// <remarks>
/// The generator only reads additional files. It never touches the file system,
/// the clock, or culture-sensitive formatting, so identical inputs always produce
/// identical sources.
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
                .Select(static (file, token) => new SchemaSourceFile(file.Path, file.GetText(token)?.ToString()))
                .Collect();

        context.RegisterSourceOutput(schemas, static (production, files) => Execute(production, files));
    }

    private static void Execute(SourceProductionContext context, ImmutableArray<SchemaSourceFile> files)
    {
        if (files.IsDefaultOrEmpty)
        {
            // A project may reference the generator before it has any schemas. Nothing
            // is emitted in that case, and the schema toolchain is never loaded.
            return;
        }

        try
        {
            RunGeneration(context, files);
        }
        catch (Exception exception) when (exception is System.IO.FileNotFoundException || exception is TypeLoadException)
        {
            // The generator carries the schema frontend as an assembly dependency. When a
            // consumer references the generator without also passing that dependency to
            // the compiler as an analyzer, the type load fails before any schema is read.
            context.ReportDiagnostic(Diagnostic.Create(
                ProtocolDiagnostics.InvalidSchema,
                Location.None,
                "The wire generator could not load the schema toolchain; CryBits.Protocol.Schema must be passed to the compiler as an analyzer"));
        }
    }

    private static void RunGeneration(SourceProductionContext context, ImmutableArray<SchemaSourceFile> files)
    {
        List<SchemaSourceFile> ordered = new List<SchemaSourceFile>(files);
        ordered.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));

        var builder = new ProtocolModelBuilder();
        ProtocolModel? model = builder.Build(ordered, context.CancellationToken);

        for (int i = 0; i < builder.Diagnostics.Count; i++)
        {
            context.ReportDiagnostic(builder.Diagnostics[i]);
        }

        if (model is null)
        {
            // A partial protocol cannot be hashed or emitted: the schema hash and the
            // message id table would describe a document the compiler never saw.
            return;
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        string source = ProtocolEmitter.Emit(model);
        context.AddSource(HintName, SourceText.From(source, Encoding.UTF8));
    }
}
