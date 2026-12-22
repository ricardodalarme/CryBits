using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using CryBits.Protocol.Schema.Canonicalization;
using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;
using CryBits.Protocol.Schema.Validation;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Generation;

/// <summary>
/// Validates <c>.cbs</c> additional files, combines them into one protocol, and
/// lowers the declarations this package emits.
/// </summary>
internal sealed class ProtocolModelBuilder
{
    /// <summary>
    /// Type names the generator itself declares in the generated namespace. A schema
    /// declaration with one of these names would collide with generated code.
    /// </summary>
    private static readonly string[] GeneratedTypeNames =
    {
        "MessageChannel",
        "MessageChannels",
        "MessageIds",
        "MessageRegistry",
        "ProtocolDecodeError",
        "ProtocolDecodeErrorCode",
        "ProtocolDecodeException",
        "ProtocolEncodeException",
        "ProtocolSchema",
        "ProtocolWire",
    };

    /// <summary>
    /// Framework types the generated code names unqualified. A schema declaration
    /// with one of these names would shadow the BCL type inside
    /// <c>CryBits.Networking.Messages</c> and break the generated codecs, so the
    /// declaration is rejected before emission.
    /// </summary>
    private static readonly string[] FrameworkTypeNames =
    {
        "ArgumentNullException",
        "BinaryPrimitives",
        "ContentHash",
        "Convert",
        "CultureInfo",
        "DecoderFallbackException",
        "EncoderFallbackException",
        "Guid",
        "IBufferWriter",
        "ReadOnlyMemory",
        "ReadOnlySpan",
        "Span",
        "UTF8Encoding",
    };

    private readonly List<Diagnostic> _diagnostics = new List<Diagnostic>();
    private readonly Dictionary<string, string> _symbols = new Dictionary<string, string>(StringComparer.Ordinal);
    private bool _hasError;

    /// <summary>Diagnostics produced while combining the schemas, in deterministic order.</summary>
    internal IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    /// <summary>Returns whether any error diagnostic prevents emission.</summary>
    internal bool HasError => _hasError;

    /// <summary>Compiles, validates, and lowers every schema file.</summary>
    /// <param name="files">Schema files sorted by path.</param>
    /// <param name="cancellationToken">Token checked before each file is parsed.</param>
    /// <returns>The protocol model, or <see langword="null"/> when an error was reported.</returns>
    internal ProtocolModel? Build(IReadOnlyList<SchemaSourceFile> files, CancellationToken cancellationToken)
    {
        var documents = new List<SchemaCompilation>(files.Count);
        bool parseFailed = false;
        for (int i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SchemaSourceFile file = files[i];
            if (file.Text is null)
            {
                Error(
                    ProtocolDiagnostics.InvalidSchema,
                    file,
                    DefaultSpan,
                    "Schema file '" + file.Path + "' could not be read as text");
                parseFailed = true;
                continue;
            }

            SchemaParseResult parsed = SchemaParser.Parse(file.Text);
            for (int d = 0; d < parsed.Diagnostics.Count; d++)
            {
                ReportSchemaDiagnostic(file, parsed.Diagnostics[d]);
            }

            if (!parsed.IsValid || parsed.Document is null)
            {
                _hasError = true;
                parseFailed = true;
                continue;
            }

            documents.Add(new SchemaCompilation(file, parsed.Document));
        }

        string? package = ValidatePackages(documents);

        // Validation runs over the merged document so a declaration in one file can
        // reference an enum or struct declared in another. When any file failed to
        // parse, the merge is incomplete and validation would only produce noise.
        if (!parseFailed)
        {
            ValidateMergedDocument(documents, package);
        }

        RegisterSymbols(documents);

        for (int i = 0; i < documents.Count; i++)
        {
            ReportUnemittedDeclarations(documents[i]);
        }

        Dictionary<string, ProtocolEnum> enums = BuildEnums(documents);
        List<string> structNames = CollectStructNames(documents);
        var wireTypes = new WireTypes(enums, structNames);
        List<ProtocolStruct> structs = BuildStructs(documents, wireTypes);
        List<ProtocolMessage> messages = BuildMessages(documents, wireTypes);

        if (_hasError)
        {
            return null;
        }

        messages.Sort(static (left, right) =>
        {
            int result = left.Id.CompareTo(right.Id);
            return result != 0 ? result : string.CompareOrdinal(left.Name, right.Name);
        });

        structs.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));

        var orderedEnums = new List<ProtocolEnum>(enums.Count);
        foreach (KeyValuePair<string, ProtocolEnum> pair in enums)
        {
            orderedEnums.Add(pair.Value);
        }

        orderedEnums.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));

        string hash = ComputeSchemaHash(documents, package);
        return new ProtocolModel(orderedEnums, structs, messages, hash);
    }

    private static readonly SourceSpan DefaultSpan = new SourceSpan(0, 0, 1, 1);

    // ----- packages and symbols ---------------------------------------------

    private void ValidateMergedDocument(List<SchemaCompilation> documents, string? package)
    {
        if (documents.Count == 0)
        {
            return;
        }

        var declarations = new List<SchemaDeclaration>();
        var owners = new Dictionary<(int Start, int Length), SchemaSourceFile>();
        var wireDeclarations = new List<WireDeclaration>();
        for (int i = 0; i < documents.Count; i++)
        {
            SchemaCompilation compilation = documents[i];
            IReadOnlyList<SchemaDeclaration> current = compilation.Document.Declarations;
            for (int d = 0; d < current.Count; d++)
            {
                SchemaDeclaration declaration = current[d];
                declarations.Add(declaration);
                if (declaration.DeclarationKind == SchemaDeclarationKind.Message
                    || declaration.DeclarationKind == SchemaDeclarationKind.Command
                    || declaration.DeclarationKind == SchemaDeclarationKind.Event)
                {
                    wireDeclarations.Add(new WireDeclaration(declaration, compilation.File));
                }

                AddOwner(owners, declaration.Span, compilation.File);
                for (int f = 0; f < declaration.Fields.Count; f++)
                {
                    AddOwner(owners, declaration.Fields[f].Span, compilation.File);
                }

                if (declaration is EnumDeclaration enumDeclaration)
                {
                    for (int m = 0; m < enumDeclaration.Members.Count; m++)
                    {
                        AddOwner(owners, enumDeclaration.Members[m].Span, compilation.File);
                    }
                }
            }
        }

        var merged = new SchemaDocument(package, declarations);
        SchemaValidationResult validated = SchemaValidator.Validate(merged);
        for (int i = 0; i < validated.Diagnostics.Count; i++)
        {
            SchemaDiagnostic diagnostic = validated.Diagnostics[i];

            // Duplicate declaration names are owned by the generated namespace symbol
            // table, and duplicate wire ids are re-detected below so each diagnostic
            // points at the file that actually owns the colliding declaration.
            if (diagnostic.Code == SchemaDiagnosticCodes.DuplicateDeclarationName
                || diagnostic.Code == SchemaDiagnosticCodes.DuplicateWireId)
            {
                continue;
            }

            SchemaSourceFile file = owners.TryGetValue(
                (diagnostic.Span.Start, diagnostic.Span.Length),
                out SchemaSourceFile? owner)
                ? owner
                : documents[0].File;
            ReportSchemaDiagnostic(file, diagnostic);
        }

        ReportNonMessageWireIdCollisions(wireDeclarations);
    }

    /// <summary>
    /// Reports a <c>CBG001</c> for every wire-id collision that is not a pure
    /// message/message collision. Pure message collisions stay with <c>CBG002</c>.
    /// Re-detecting instead of forwarding the merged diagnostic keeps the location
    /// attached to the file that declares the colliding command or event.
    /// </summary>
    private void ReportNonMessageWireIdCollisions(List<WireDeclaration> declarations)
    {
        var firstById = new Dictionary<int, WireDeclaration>();
        for (int i = 0; i < declarations.Count; i++)
        {
            WireDeclaration current = declarations[i];
            if (!current.Declaration.Id.HasValue)
            {
                // Missing ids are reported by the merged validator.
                continue;
            }

            int id = current.Declaration.Id.Value;
            if (!firstById.TryGetValue(id, out WireDeclaration first))
            {
                firstById.Add(id, current);
                continue;
            }

            if (current.Declaration.DeclarationKind == SchemaDeclarationKind.Message
                && first.Declaration.DeclarationKind == SchemaDeclarationKind.Message)
            {
                // CBG002 covers message/message collisions.
                continue;
            }

            Error(
                ProtocolDiagnostics.InvalidSchema,
                current.File,
                current.Declaration.Span,
                "Wire id " + id.ToString(CultureInfo.InvariantCulture) + " of "
                    + KindName(current.Declaration) + " '" + current.Declaration.Name
                    + "' is already used by " + KindName(first.Declaration) + " '"
                    + first.Declaration.Name + "'");
        }
    }

    private static void AddOwner(
        Dictionary<(int Start, int Length), SchemaSourceFile> owners,
        SourceSpan span,
        SchemaSourceFile file)
    {
        if (!owners.ContainsKey((span.Start, span.Length)))
        {
            owners.Add((span.Start, span.Length), file);
        }
    }

    private readonly struct WireDeclaration
    {
        internal WireDeclaration(SchemaDeclaration declaration, SchemaSourceFile file)
        {
            Declaration = declaration;
            File = file;
        }

        internal SchemaDeclaration Declaration { get; }

        internal SchemaSourceFile File { get; }
    }

    /// <summary>
    /// Verifies every schema file declares the same package and returns it. Files
    /// are combined into one document for hashing, so mixed packages cannot be
    /// represented.
    /// </summary>
    private string? ValidatePackages(List<SchemaCompilation> documents)
    {
        if (documents.Count == 0)
        {
            return null;
        }

        string? package = documents[0].Document.Package;
        for (int i = 1; i < documents.Count; i++)
        {
            SchemaCompilation compilation = documents[i];
            if (!string.Equals(compilation.Document.Package, package, StringComparison.Ordinal))
            {
                Error(
                    ProtocolDiagnostics.InvalidSchema,
                    compilation.File,
                    DefaultSpan,
                    "Schema file '" + compilation.File.Path + "' declares package '"
                        + Format(compilation.Document.Package) + "' but '" + documents[0].File.Path
                        + "' declares '" + Format(package) + "'; all protocol schemas must share one package");
            }
        }

        return package;
    }

    private void RegisterSymbols(List<SchemaCompilation> documents)
    {
        for (int i = 0; i < GeneratedTypeNames.Length; i++)
        {
            _symbols.Add(GeneratedTypeNames[i], "generated type '" + GeneratedTypeNames[i] + "'");
        }

        for (int i = 0; i < FrameworkTypeNames.Length; i++)
        {
            _symbols.Add(
                FrameworkTypeNames[i],
                "framework type '" + FrameworkTypeNames[i] + "' referenced by the generated code");
        }

        for (int i = 0; i < documents.Count; i++)
        {
            SchemaCompilation compilation = documents[i];
            IReadOnlyList<SchemaDeclaration> declarations = compilation.Document.Declarations;
            for (int d = 0; d < declarations.Count; d++)
            {
                SchemaDeclaration declaration = declarations[d];
                string description = KindName(declaration) + " '" + declaration.Name + "'";
                if (!IdentifierNaming.IsValidDeclarationName(declaration.Name))
                {
                    Error(
                        ProtocolDiagnostics.InvalidSchema,
                        compilation.File,
                        declaration.Span,
                        description + " is not a valid C# identifier; schema names cannot be C# keywords or contain unsupported characters");
                    continue;
                }

                RegisterSymbol(compilation.File, declaration.Span, declaration.Name, description);
                if (declaration is MessageDeclaration
                    && IdentifierNaming.IsReservedMessageIdConstant(declaration.Name))
                {
                    Error(
                        ProtocolDiagnostics.InvalidSchema,
                        compilation.File,
                        declaration.Span,
                        "Message '" + declaration.Name
                            + "' would hide the inherited object member of the same name in the generated MessageIds table");
                }

                if (declaration is EnumDeclaration)
                {
                    RegisterSymbol(
                        compilation.File,
                        declaration.Span,
                        declaration.Name + "Wire",
                        "wire helper for enum '" + declaration.Name + "'");
                }
            }
        }
    }

    private void RegisterSymbol(SchemaSourceFile file, SourceSpan span, string symbol, string description)
    {
        if (_symbols.TryGetValue(symbol, out string? existing))
        {
            Error(
                ProtocolDiagnostics.InvalidSchema,
                file,
                span,
                description + " collides with " + existing + " in the generated protocol namespace");
            return;
        }

        _symbols.Add(symbol, description);
    }

    // ----- lowering ----------------------------------------------------------

    private Dictionary<string, ProtocolEnum> BuildEnums(List<SchemaCompilation> documents)
    {
        var enums = new Dictionary<string, ProtocolEnum>(StringComparer.Ordinal);
        for (int i = 0; i < documents.Count; i++)
        {
            SchemaCompilation compilation = documents[i];
            IReadOnlyList<SchemaDeclaration> declarations = compilation.Document.Declarations;
            for (int d = 0; d < declarations.Count; d++)
            {
                if (declarations[d] is EnumDeclaration declaration
                    && !enums.ContainsKey(declaration.Name))
                {
                    enums.Add(declaration.Name, LowerEnum(declaration));
                }
            }
        }

        return enums;
    }

    private static ProtocolEnum LowerEnum(EnumDeclaration declaration)
    {
        var members = new List<ProtocolEnumMember>(declaration.Members.Count);
        int minimum = int.MaxValue;
        int maximum = int.MinValue;
        for (int i = 0; i < declaration.Members.Count; i++)
        {
            EnumMember member = declaration.Members[i];
            members.Add(new ProtocolEnumMember(member.Name, member.Value));
            if (member.Value < minimum)
            {
                minimum = member.Value;
            }

            if (member.Value > maximum)
            {
                maximum = member.Value;
            }
        }

        string underlying = "int";
        if (minimum >= 0 && maximum <= byte.MaxValue)
        {
            underlying = "byte";
        }
        else if (minimum >= 0 && maximum <= ushort.MaxValue)
        {
            underlying = "ushort";
        }

        return new ProtocolEnum(declaration.Name, members, underlying);
    }

    private static List<string> CollectStructNames(List<SchemaCompilation> documents)
    {
        var names = new List<string>();
        for (int i = 0; i < documents.Count; i++)
        {
            IReadOnlyList<SchemaDeclaration> declarations = documents[i].Document.Declarations;
            for (int d = 0; d < declarations.Count; d++)
            {
                if (declarations[d] is StructDeclaration declaration && !names.Contains(declaration.Name))
                {
                    names.Add(declaration.Name);
                }
            }
        }

        return names;
    }

    private List<ProtocolStruct> BuildStructs(List<SchemaCompilation> documents, WireTypes wireTypes)
    {
        var structs = new List<ProtocolStruct>();
        for (int i = 0; i < documents.Count; i++)
        {
            SchemaCompilation compilation = documents[i];
            IReadOnlyList<SchemaDeclaration> declarations = compilation.Document.Declarations;
            for (int d = 0; d < declarations.Count; d++)
            {
                if (declarations[d] is not StructDeclaration declaration)
                {
                    continue;
                }

                IReadOnlyList<ProtocolField>? fields = LowerFields(
                    compilation.File,
                    "struct",
                    declaration.Name,
                    declaration.Fields,
                    wireTypes);
                if (fields is not null)
                {
                    structs.Add(new ProtocolStruct(declaration.Name, fields));
                }
            }
        }

        return structs;
    }

    private List<ProtocolMessage> BuildMessages(List<SchemaCompilation> documents, WireTypes wireTypes)
    {
        var messages = new List<ProtocolMessage>();
        var ids = new Dictionary<int, string>();

        for (int i = 0; i < documents.Count; i++)
        {
            SchemaCompilation compilation = documents[i];
            IReadOnlyList<SchemaDeclaration> declarations = compilation.Document.Declarations;
            for (int d = 0; d < declarations.Count; d++)
            {
                if (declarations[d] is not MessageDeclaration declaration)
                {
                    continue;
                }

                if (declaration.Id is null)
                {
                    Error(
                        ProtocolDiagnostics.InvalidSchema,
                        compilation.File,
                        declaration.Span,
                        "Message '" + declaration.Name + "' has no wire id");
                    continue;
                }

                int id = declaration.Id.Value;
                if (id < SchemaLimits.WireIdMin || id > SchemaLimits.WireIdMax)
                {
                    Error(
                        ProtocolDiagnostics.MessageIdOutOfRange,
                        compilation.File,
                        declaration.Span,
                        id.ToString(CultureInfo.InvariantCulture));
                    continue;
                }

                if (ids.TryGetValue(id, out _))
                {
                    // A duplicate id makes the id table ambiguous, so the whole
                    // protocol is rejected. CBG002 is the only diagnostic: the merged
                    // semantic duplicate-wire-id result is filtered out.
                    Error(
                        ProtocolDiagnostics.DuplicateMessageId,
                        compilation.File,
                        declaration.Span,
                        id.ToString(CultureInfo.InvariantCulture));
                    continue;
                }

                ids.Add(id, declaration.Name);

                IReadOnlyList<ProtocolField>? fields = LowerFields(
                    compilation.File,
                    "message",
                    declaration.Name,
                    declaration.Fields,
                    wireTypes);
                if (fields is not null)
                {
                    messages.Add(new ProtocolMessage(
                        declaration.Name,
                        id,
                        ChannelName(declaration.Channel),
                        fields));
                }
            }
        }

        return messages;
    }

    private List<ProtocolField>? LowerFields(
        SchemaSourceFile file,
        string kind,
        string declarationName,
        IReadOnlyList<FieldDeclaration> source,
        WireTypes wireTypes)
    {
        var sorted = new List<FieldDeclaration>(source);
        sorted.Sort(static (left, right) => left.Id.CompareTo(right.Id));

        var fields = new List<ProtocolField>(sorted.Count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        bool valid = true;

        for (int i = 0; i < sorted.Count; i++)
        {
            FieldDeclaration field = sorted[i];
            if (!wireTypes.TryMap(field.Type, out string csharpType, out string error))
            {
                Error(
                    ProtocolDiagnostics.UnsupportedWireType,
                    file,
                    field.Span,
                    "Field '" + field.Name + "' of " + kind + " '" + declarationName
                        + "' uses an unsupported wire type: " + error);
                valid = false;
                continue;
            }

            string propertyName = IdentifierNaming.ToPascalCase(field.Name);
            if (IdentifierNaming.IsReservedPayloadMember(propertyName))
            {
                Error(
                    ProtocolDiagnostics.InvalidSchema,
                    file,
                    field.Span,
                    "Field '" + field.Name + "' of " + kind + " '" + declarationName
                        + "' produces the reserved generated member name '" + propertyName + "'");
                valid = false;
                continue;
            }

            if (!names.Add(propertyName))
            {
                Error(
                    ProtocolDiagnostics.InvalidSchema,
                    file,
                    field.Span,
                    "Fields of " + kind + " '" + declarationName + "' produce the duplicate member name '"
                        + propertyName + "'");
                valid = false;
                continue;
            }

            if (string.Equals(propertyName, declarationName, StringComparison.Ordinal))
            {
                Error(
                    ProtocolDiagnostics.InvalidSchema,
                    file,
                    field.Span,
                    "Field '" + field.Name + "' of " + kind + " '" + declarationName
                        + "' collides with the payload type name");
                valid = false;
                continue;
            }

            fields.Add(new ProtocolField(
                field.Id,
                field.Name,
                propertyName,
                IdentifierNaming.ToCamelCase(propertyName),
                field.Type,
                csharpType));
        }

        return valid ? fields : null;
    }

    private void ReportUnemittedDeclarations(SchemaCompilation compilation)
    {
        IReadOnlyList<SchemaDeclaration> declarations = compilation.Document.Declarations;
        for (int i = 0; i < declarations.Count; i++)
        {
            SchemaDeclaration declaration = declarations[i];
            string kind;
            switch (declaration.DeclarationKind)
            {
                case SchemaDeclarationKind.Component:
                    kind = "component";
                    break;
                case SchemaDeclarationKind.Command:
                    kind = "command";
                    break;
                case SchemaDeclarationKind.Event:
                    kind = "event";
                    break;
                default:
                    continue;
            }

            _diagnostics.Add(Diagnostic.Create(
                ProtocolDiagnostics.DeclarationNotEmitted,
                DiagnosticLocations.FromSpan(compilation.File, declaration.Span),
                declaration.Name,
                kind,
                "a later generator owns it"));
        }
    }

    private void ReportSchemaDiagnostic(SchemaSourceFile file, SchemaDiagnostic diagnostic)
    {
        DiagnosticSeverity severity = diagnostic.Severity == SchemaSeverity.Warning
            ? DiagnosticSeverity.Warning
            : DiagnosticSeverity.Error;

        if (severity == DiagnosticSeverity.Error)
        {
            _hasError = true;
        }

        _diagnostics.Add(Diagnostic.Create(
            ProtocolDiagnostics.InvalidSchema,
            DiagnosticLocations.FromSpan(file, diagnostic.Span),
            severity,
            additionalLocations: null,
            properties: null,
            diagnostic.Code + ": " + diagnostic.Message));
    }

    /// <summary>
    /// Hashes the canonical text of the merged protocol document. Merging before
    /// canonicalizing makes the hash independent of how declarations are split
    /// across files.
    /// </summary>
    private static string ComputeSchemaHash(List<SchemaCompilation> documents, string? package)
    {
        var declarations = new List<SchemaDeclaration>();
        for (int i = 0; i < documents.Count; i++)
        {
            IReadOnlyList<SchemaDeclaration> current = documents[i].Document.Declarations;
            for (int d = 0; d < current.Count; d++)
            {
                declarations.Add(current[d]);
            }
        }

        string canonical = SchemaCanonicalizer.Canonicalize(new SchemaDocument(package, declarations));
        byte[] bytes = Encoding.UTF8.GetBytes(canonical);
        using (SHA256 sha = SHA256.Create())
        {
            byte[] digest = sha.ComputeHash(bytes);
            var hex = new StringBuilder(digest.Length * 2);
            for (int i = 0; i < digest.Length; i++)
            {
                hex.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
            }

            return hex.ToString();
        }
    }

    private static string KindName(SchemaDeclaration declaration)
    {
        switch (declaration.DeclarationKind)
        {
            case SchemaDeclarationKind.Enum:
                return "enum";
            case SchemaDeclarationKind.Struct:
                return "struct";
            case SchemaDeclarationKind.Message:
                return "message";
            case SchemaDeclarationKind.Component:
                return "component";
            case SchemaDeclarationKind.Command:
                return "command";
            case SchemaDeclarationKind.Event:
                return "event";
            default:
                return "declaration";
        }
    }

    private static string ChannelName(ChannelKind channel)
    {
        switch (channel)
        {
            case ChannelKind.Control:
                return "control";
            case ChannelKind.Commands:
                return "commands";
            case ChannelKind.Bulk:
                return "bulk";
            case ChannelKind.Snapshots:
                return "snapshots";
            default:
                return "control";
        }
    }

    private static string Format(string? value)
    {
        return value ?? "<none>";
    }

    private void Error(
        DiagnosticDescriptor descriptor,
        SchemaSourceFile file,
        SourceSpan span,
        params object[] args)
    {
        _hasError = true;
        _diagnostics.Add(Diagnostic.Create(descriptor, DiagnosticLocations.FromSpan(file, span), args));
    }

    private sealed class SchemaCompilation
    {
        internal SchemaCompilation(SchemaSourceFile file, SchemaDocument document)
        {
            File = file;
            Document = document;
        }

        internal SchemaSourceFile File { get; }

        internal SchemaDocument Document { get; }
    }
}
