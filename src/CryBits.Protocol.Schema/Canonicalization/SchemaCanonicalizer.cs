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
/// Declarations are ordered by kind (enums, structs, messages, components,
/// commands, events) and then by name; fields by id; enum members by value then
/// name; flags are
/// sorted and reserved ranges are sorted and coalesced into maximal ranges, so
/// <c>10-12</c>, <c>10, 11, 12</c>, <c>10-12, 13</c>, and <c>10-13</c> all produce
/// the same text. The document must be semantically valid; documents whose
/// declarations require an id but have none are rejected instead of emitting a
/// placeholder. Hand-constructed documents with undefined enum values may still
/// throw <see cref="ArgumentOutOfRangeException"/>.
/// </remarks>
public static class SchemaCanonicalizer
{
    /// <summary>Canonicalizes a schema document.</summary>
    /// <param name="document">Document to canonicalize.</param>
    /// <returns>Deterministic schema text using <c>\n</c> line endings and exactly one trailing newline.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// A declaration that requires an id (component, message, command, or event) has
    /// no id. Canonical text is never synthesized from an invalid document.
    /// </exception>
    public static string Canonicalize(SchemaDocument document)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        var blocks = new List<string>(document.Declarations.Count + 1);
        if (!string.IsNullOrEmpty(document.Package))
        {
            blocks.Add("package " + document.Package + ";");
        }

        var declarations = new List<SchemaDeclaration>(document.Declarations);
        declarations.Sort(CompareDeclarations);
        for (int i = 0; i < declarations.Count; i++)
        {
            blocks.Add(WriteDeclaration(declarations[i]));
        }

        if (blocks.Count == 0)
        {
            return string.Empty;
        }

        return string.Join("\n\n", blocks) + "\n";
    }

    private static string WriteDeclaration(SchemaDeclaration declaration)
    {
        var builder = new StringBuilder();
        switch (declaration.DeclarationKind)
        {
            case SchemaDeclarationKind.Enum:
                WriteEnum(builder, (EnumDeclaration)declaration);
                break;
            case SchemaDeclarationKind.Struct:
                WriteContainer(builder, "struct", declaration, string.Empty);
                break;
            case SchemaDeclarationKind.Component:
                WriteComponent(builder, (ComponentDeclaration)declaration);
                break;
            case SchemaDeclarationKind.Message:
                WriteMessage(builder, (MessageDeclaration)declaration);
                break;
            case SchemaDeclarationKind.Command:
                WriteContainer(builder, "command", declaration, HeaderWithId(declaration));
                break;
            case SchemaDeclarationKind.Event:
                WriteContainer(builder, "event", declaration, HeaderWithId(declaration));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(declaration), declaration.DeclarationKind, "Unknown declaration kind.");
        }

        return builder.ToString();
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

        builder.Append('}');
    }

    private static void WriteComponent(StringBuilder builder, ComponentDeclaration declaration)
    {
        var header = new StringBuilder("(id = ");
        header.Append(FormatId(declaration));
        AppendFlags(header, declaration.Flags);
        header.Append(')');
        WriteContainer(builder, "component", declaration, header.ToString());
    }

    private static void WriteMessage(StringBuilder builder, MessageDeclaration declaration)
    {
        string header = "(id = " + FormatId(declaration)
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
        builder.Append('}');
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

        var ranges = CoalesceRanges(declaration.ReservedRanges);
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

    /// <summary>
    /// Sorts reserved ranges and coalesces every overlapping or adjacent group into
    /// one maximal range. Coalescing is what makes <c>10-12</c>, <c>10, 11, 12</c>,
    /// <c>10-12, 13</c>, and <c>10-13</c> produce identical canonical text.
    /// </summary>
    private static List<ReservedRange> CoalesceRanges(IReadOnlyList<ReservedRange> source)
    {
        var ranges = new List<ReservedRange>(source);
        ranges.Sort(CompareRanges);

        var coalesced = new List<ReservedRange>(ranges.Count);
        for (int i = 0; i < ranges.Count; i++)
        {
            ReservedRange current = ranges[i];
            if (coalesced.Count == 0)
            {
                coalesced.Add(current);
                continue;
            }

            ReservedRange previous = coalesced[coalesced.Count - 1];
            if ((long)current.Start <= (long)previous.End + 1)
            {
                int end = current.End > previous.End ? current.End : previous.End;
                coalesced[coalesced.Count - 1] = new ReservedRange(previous.Start, end);
            }
            else
            {
                coalesced.Add(current);
            }
        }

        return coalesced;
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
        return "(id = " + FormatId(declaration) + ")";
    }

    private static string FormatId(SchemaDeclaration declaration)
    {
        if (!declaration.Id.HasValue)
        {
            throw new InvalidOperationException(
                "The " + declaration.DeclarationKind.ToString().ToLowerInvariant() + " '"
                    + declaration.Name + "' has no id and cannot be canonicalized.");
        }

        return Format(declaration.Id.Value);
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
