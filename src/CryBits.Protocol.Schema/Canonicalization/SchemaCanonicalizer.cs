using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CryBits.Protocol.Schema.Canonicalization;

/// <summary>
/// Produces the deterministic semantic text form of a schema document. The text
/// contains no comments, uses invariant formatting, and is independent of source
/// ordering, whitespace, comments, and line endings. The schema hash is computed
/// from this text.
/// </summary>
/// <remarks>
/// Declarations are ordered by kind (enums, components, messages, commands, events)
/// and then by name; fields by id; enum members by value then name; flags and
/// reserved ranges are sorted. The document is expected to be valid; hand-constructed
/// documents with undefined enum values may throw <see cref="ArgumentOutOfRangeException"/>.
/// </remarks>
public static class SchemaCanonicalizer
{
    /// <summary>Canonicalizes a schema document.</summary>
    /// <param name="document">Document to canonicalize.</param>
    /// <returns>Deterministic schema text using <c>\n</c> line endings and a trailing newline.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    public static string Canonicalize(SchemaDocument document)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        var builder = new StringBuilder();

        if (!string.IsNullOrEmpty(document.Package))
        {
            builder.Append("package ").Append(document.Package).Append(';').Append('\n').Append('\n');
        }

        var declarations = new List<SchemaDeclaration>(document.Declarations);
        declarations.Sort(CompareDeclarations);

        for (int i = 0; i < declarations.Count; i++)
        {
            if (i > 0)
            {
                builder.Append('\n');
            }

            WriteDeclaration(builder, declarations[i]);
        }

        return builder.ToString();
    }

    private static void WriteDeclaration(StringBuilder builder, SchemaDeclaration declaration)
    {
        switch (declaration.DeclarationKind)
        {
            case SchemaDeclarationKind.Enum:
                WriteEnum(builder, (EnumDeclaration)declaration);
                return;
            case SchemaDeclarationKind.Component:
                WriteComponent(builder, (ComponentDeclaration)declaration);
                return;
            case SchemaDeclarationKind.Message:
                WriteMessage(builder, (MessageDeclaration)declaration);
                return;
            case SchemaDeclarationKind.Command:
                WriteContainer(builder, "command", declaration, HeaderWithId(declaration));
                return;
            case SchemaDeclarationKind.Event:
                WriteContainer(builder, "event", declaration, HeaderWithId(declaration));
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(declaration), declaration.DeclarationKind, "Unknown declaration kind.");
        }
    }

    private static void WriteEnum(StringBuilder builder, EnumDeclaration declaration)
    {
        builder.Append("enum ").Append(declaration.Name).Append(" {\n");

        var members = new List<EnumMember>(declaration.Members);
        members.Sort(CompareEnumMembers);
        for (int i = 0; i < members.Count; i++)
        {
            builder.Append("  ").Append(members[i].Name).Append(" = ")
                .Append(Format(members[i].Value)).Append(";\n");
        }

        builder.Append("}\n");
    }

    private static void WriteComponent(StringBuilder builder, ComponentDeclaration declaration)
    {
        var header = new StringBuilder("(id = ");
        header.Append(FormatId(declaration.Id));
        AppendFlags(header, declaration.Flags);
        header.Append(')');
        WriteContainer(builder, "component", declaration, header.ToString());
    }

    private static void WriteMessage(StringBuilder builder, MessageDeclaration declaration)
    {
        string header = "(id = " + FormatId(declaration.Id)
            + ", channel = " + SchemaKeywords.ChannelName(declaration.Channel) + ")";
        WriteContainer(builder, "message", declaration, header);
    }

    private static void WriteContainer(
        StringBuilder builder,
        string keyword,
        SchemaDeclaration declaration,
        string header)
    {
        builder.Append(keyword).Append(' ').Append(declaration.Name).Append(header).Append(" {\n");
        WriteBody(builder, declaration);
        builder.Append("}\n");
    }

    private static void WriteBody(StringBuilder builder, SchemaDeclaration declaration)
    {
        var fields = new List<FieldDeclaration>(declaration.Fields);
        fields.Sort(CompareFields);
        for (int i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            builder.Append("  ").Append(Format(field.Id)).Append(": ");
            WriteType(builder, field.Type);
            builder.Append(' ').Append(field.Name);
            if (field.DefaultValue != null)
            {
                builder.Append(" = ").Append(field.DefaultValue);
            }

            builder.Append(";\n");
        }

        var ranges = new List<ReservedRange>(declaration.ReservedRanges);
        ranges.Sort(CompareRanges);
        if (ranges.Count > 0)
        {
            builder.Append("  reserved ");
            for (int i = 0; i < ranges.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                ReservedRange range = ranges[i];
                builder.Append(Format(range.Start));
                if (range.End != range.Start)
                {
                    builder.Append('-').Append(Format(range.End));
                }
            }

            builder.Append(";\n");
        }
    }

    private static void WriteType(StringBuilder builder, TypeReference type)
    {
        switch (type.TypeKind)
        {
            case TypeReferenceKind.Primitive:
                builder.Append(SchemaKeywords.PrimitiveName(((PrimitiveTypeReference)type).Primitive));
                return;
            case TypeReferenceKind.Named:
                builder.Append(((NamedTypeReference)type).Name);
                return;
            case TypeReferenceKind.Array:
                var array = (ArrayTypeReference)type;
                builder.Append("array<");
                WriteType(builder, array.Element);
                builder.Append(", ").Append(Format(array.Length)).Append('>');
                return;
            case TypeReferenceKind.Optional:
                builder.Append("optional<");
                WriteType(builder, ((OptionalTypeReference)type).Element);
                builder.Append('>');
                return;
            case TypeReferenceKind.FixedString:
                builder.Append("fixed_string<").Append(Format(((FixedStringTypeReference)type).Length)).Append('>');
                return;
            case TypeReferenceKind.ContentId:
                builder.Append("content_id<").Append(((ContentIdTypeReference)type).TypeName).Append('>');
                return;
            case TypeReferenceKind.AssetId:
                builder.Append("asset_id");
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type.TypeKind, "Unknown type reference kind.");
        }
    }

    private static void AppendFlags(StringBuilder builder, ComponentFlags flags)
    {
        if (flags == ComponentFlags.None)
        {
            return;
        }

        builder.Append(", flags = ");
        bool first = true;
        AppendFlag(builder, flags, ComponentFlags.Replicated, ref first);
        AppendFlag(builder, flags, ComponentFlags.ServerOnly, ref first);
        AppendFlag(builder, flags, ComponentFlags.Persistent, ref first);
    }

    private static void AppendFlag(
        StringBuilder builder,
        ComponentFlags flags,
        ComponentFlags flag,
        ref bool first)
    {
        if ((flags & flag) != flag)
        {
            return;
        }

        if (!first)
        {
            builder.Append(" | ");
        }

        builder.Append(SchemaKeywords.FlagName(flag));
        first = false;
    }

    private static string HeaderWithId(SchemaDeclaration declaration)
    {
        return "(id = " + FormatId(declaration.Id) + ")";
    }

    private static string FormatId(int? id)
    {
        return id.HasValue ? Format(id.Value) : "0";
    }

    private static string Format(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static int CompareDeclarations(SchemaDeclaration left, SchemaDeclaration right)
    {
        int result = left.DeclarationKind.CompareTo(right.DeclarationKind);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Name, right.Name);
        if (result != 0)
        {
            return result;
        }

        return left.Span.Start.CompareTo(right.Span.Start);
    }

    private static int CompareFields(FieldDeclaration left, FieldDeclaration right)
    {
        int result = left.Id.CompareTo(right.Id);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Name, right.Name);
        if (result != 0)
        {
            return result;
        }

        return left.Span.Start.CompareTo(right.Span.Start);
    }

    private static int CompareEnumMembers(EnumMember left, EnumMember right)
    {
        int result = left.Value.CompareTo(right.Value);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Name, right.Name);
        if (result != 0)
        {
            return result;
        }

        return left.Span.Start.CompareTo(right.Span.Start);
    }

    private static int CompareRanges(ReservedRange left, ReservedRange right)
    {
        int result = left.Start.CompareTo(right.Start);
        return result != 0 ? result : left.End.CompareTo(right.End);
    }
}
