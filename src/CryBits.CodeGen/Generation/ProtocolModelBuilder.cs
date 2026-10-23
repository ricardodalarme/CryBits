using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CryBits.Protocol.Schema;
using CryBits.Protocol.Schema.Canonicalization;
using CryBits.Protocol.Schema.Model;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Generation;

/// <summary>
/// Validates <c>.cbs</c> additional files, combines them into one protocol, and
/// lowers the declarations this package emits.
/// </summary>
internal sealed class ProtocolModelBuilder
{
    private static readonly HashSet<string> GeneratedTypeNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "MessageIds",
        "MessageIdsRegistry",
        "MessageRegistry",
        "ProtocolDecodeException",
        "ProtocolEncodeException",
        "ProtocolSchema",
        "ProtocolWire",
    };

    private readonly List<Diagnostic> _diagnostics = new List<Diagnostic>();
    private bool _hasError;

    /// <summary>Diagnostics produced while combining the schemas, in deterministic order.</summary>
    internal IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    /// <summary>Returns whether any error diagnostic prevents emission.</summary>
    internal bool HasError => _hasError;

    /// <summary>Compiles, validates, and lowers every schema file.</summary>
    /// <param name="files">Schema files sorted by path.</param>
    /// <returns>The protocol model, or <see langword="null"/> when an error was reported.</returns>
    internal ProtocolModel? Build(IReadOnlyList<SchemaSourceFile> files)
    {
        var documents = new List<SchemaCompilation>(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            SchemaCompileResult result = SchemaFrontend.Compile(files[i].Text);
            for (int d = 0; d < result.Diagnostics.Count; d++)
            {
                ReportSchemaDiagnostic(files[i], result.Diagnostics[d]);
            }

            if (!result.IsValid || result.Document is null)
            {
                _hasError = true;
                continue;
            }

            documents.Add(new SchemaCompilation(files[i], result.Document));
        }

        for (int i = 0; i < documents.Count; i++)
        {
            ReportUnemittedDeclarations(documents[i]);
        }

        Dictionary<string, ProtocolEnum> enums = BuildEnums(documents);
        List<ProtocolMessage> messages = BuildMessages(documents, enums);

        if (_hasError)
        {
            return null;
        }

        messages.Sort(static (left, right) =>
        {
            int result = left.Id.CompareTo(right.Id);
            return result != 0 ? result : string.CompareOrdinal(left.Name, right.Name);
        });

        var orderedEnums = new List<ProtocolEnum>(enums.Count);
        foreach (KeyValuePair<string, ProtocolEnum> pair in enums)
        {
            orderedEnums.Add(pair.Value);
        }

        orderedEnums.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));

        string hash = ComputeSchemaHash(documents);
        if (hash.Length == 0)
        {
            return null;
        }

        return new ProtocolModel(orderedEnums, messages, hash);
    }

    private Dictionary<string, ProtocolEnum> BuildEnums(List<SchemaCompilation> documents)
    {
        var enums = new Dictionary<string, ProtocolEnum>(StringComparer.Ordinal);
        for (int i = 0; i < documents.Count; i++)
        {
            SchemaCompilation compilation = documents[i];
            IReadOnlyList<SchemaDeclaration> declarations = compilation.Document.Declarations;
            for (int d = 0; d < declarations.Count; d++)
            {
                if (declarations[d] is not EnumDeclaration declaration)
                {
                    continue;
                }

                if (GeneratedTypeNames.Contains(declaration.Name))
                {
                    Error(
                        ProtocolDiagnostics.InvalidSchema,
                        compilation.File,
                        declaration.Span,
                        "Enum '" + declaration.Name + "' collides with a generated protocol type");
                    continue;
                }

                if (enums.ContainsKey(declaration.Name))
                {
                    Error(
                        ProtocolDiagnostics.InvalidSchema,
                        compilation.File,
                        declaration.Span,
                        "Enum '" + declaration.Name + "' is declared more than once across the protocol schemas");
                    continue;
                }

                enums.Add(declaration.Name, LowerEnum(declaration));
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

    private List<ProtocolMessage> BuildMessages(
        List<SchemaCompilation> documents,
        Dictionary<string, ProtocolEnum> enums)
    {
        var messages = new List<ProtocolMessage>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ids = new Dictionary<int, string>();
        var wireTypes = new WireTypes(enums);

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

                if (GeneratedTypeNames.Contains(declaration.Name))
                {
                    Error(
                        ProtocolDiagnostics.InvalidSchema,
                        compilation.File,
                        declaration.Span,
                        "Message '" + declaration.Name + "' collides with a generated protocol type");
                    continue;
                }

                if (!names.Add(declaration.Name))
                {
                    Error(
                        ProtocolDiagnostics.InvalidSchema,
                        compilation.File,
                        declaration.Span,
                        "Message '" + declaration.Name + "' is declared more than once across the protocol schemas");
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

                if (ids.TryGetValue(id, out string? existing))
                {
                    Error(
                        ProtocolDiagnostics.DuplicateMessageId,
                        compilation.File,
                        declaration.Span,
                        id.ToString(CultureInfo.InvariantCulture));
                    _diagnostics.Add(Diagnostic.Create(
                        ProtocolDiagnostics.InvalidSchema,
                        DiagnosticLocations.FromSpan(compilation.File, declaration.Span),
                        "Message '" + declaration.Name + "' reuses the id already declared by '" + existing + "'"));
                    continue;
                }

                ids.Add(id, declaration.Name);

                ProtocolMessage? message = LowerMessage(compilation.File, declaration, wireTypes);
                if (message is not null)
                {
                    messages.Add(message);
                }
            }
        }

        return messages;
    }

    private ProtocolMessage? LowerMessage(
        SchemaSourceFile file,
        MessageDeclaration declaration,
        WireTypes wireTypes)
    {
        var sorted = new List<FieldDeclaration>(declaration.Fields);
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
                    "Field '" + field.Name + "' of message '" + declaration.Name + "' uses an unsupported wire type: " + error);
                valid = false;
                continue;
            }

            string propertyName = IdentifierNaming.ToPascalCase(field.Name);
            if (!names.Add(propertyName))
            {
                Error(
                    ProtocolDiagnostics.InvalidSchema,
                    file,
                    field.Span,
                    "Fields of message '" + declaration.Name + "' produce the duplicate member name '" + propertyName + "'");
                valid = false;
                continue;
            }

            if (string.Equals(propertyName, declaration.Name, StringComparison.Ordinal))
            {
                Error(
                    ProtocolDiagnostics.InvalidSchema,
                    file,
                    field.Span,
                    "Field '" + field.Name + "' of message '" + declaration.Name + "' collides with the payload type name");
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

        if (!valid)
        {
            return null;
        }

        return new ProtocolMessage(
            declaration.Name,
            declaration.Id!.Value,
            ChannelName(declaration.Channel),
            fields);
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

    private static string ComputeSchemaHash(List<SchemaCompilation> documents)
    {
        var text = new StringBuilder();
        for (int i = 0; i < documents.Count; i++)
        {
            text.Append(SchemaCanonicalizer.Canonicalize(documents[i].Document));
        }

        byte[] canonical = Encoding.UTF8.GetBytes(text.ToString());
        using (SHA256 sha = SHA256.Create())
        {
            byte[] digest = sha.ComputeHash(canonical);
            var hex = new StringBuilder(digest.Length * 2);
            for (int i = 0; i < digest.Length; i++)
            {
                hex.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
            }

            return hex.ToString();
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
