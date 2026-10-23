using System;
using System.Collections.Generic;
using System.Globalization;
using CryBits.Protocol.Schema.Model;

namespace CryBits.CodeGen.Generation;

/// <summary>
/// Maps schema type references onto the generated C# surface and rejects shapes
/// the wire format cannot encode.
/// </summary>
internal sealed class WireTypes
{
    private readonly IReadOnlyDictionary<string, ProtocolEnum> _enums;
    private readonly HashSet<string> _structNames;

    /// <summary>Initializes a mapper over the protocol enums and structs.</summary>
    /// <param name="enums">Enums declared by the protocol, keyed by name.</param>
    /// <param name="structNames">Names of the structs declared by the protocol.</param>
    internal WireTypes(
        IReadOnlyDictionary<string, ProtocolEnum> enums,
        IEnumerable<string> structNames)
    {
        _enums = enums;
        _structNames = new HashSet<string>(structNames, StringComparer.Ordinal);
    }

    /// <summary>Validates a type reference and returns its generated C# type name.</summary>
    /// <param name="type">Type reference to map.</param>
    /// <param name="csharpType">Generated C# type name when the mapping succeeds.</param>
    /// <param name="error">Reason the mapping failed, without a trailing period.</param>
    /// <returns><see langword="true"/> when the type can be encoded on the wire.</returns>
    internal bool TryMap(TypeReference type, out string csharpType, out string error)
    {
        csharpType = string.Empty;
        error = string.Empty;

        switch (type)
        {
            case PrimitiveTypeReference primitive:
                csharpType = PrimitiveCSharpType(primitive.Primitive);
                return true;

            case NamedTypeReference named:
                if (_enums.ContainsKey(named.Name) || _structNames.Contains(named.Name))
                {
                    csharpType = IdentifierNaming.Escape(named.Name);
                    return true;
                }

                error = "Named type '" + named.Name + "' does not resolve to a declared enum or struct";
                return false;

            case FixedStringTypeReference fixedString:
                if (fixedString.Length < 1 || fixedString.Length > 65535)
                {
                    error = "Fixed string length " + Format(fixedString.Length) + " is outside 1..65535";
                    return false;
                }

                csharpType = "string";
                return true;

            case ContentIdTypeReference:
            case AssetIdTypeReference:
                csharpType = "Guid";
                return true;

            case OptionalTypeReference optional:
                if (optional.Element is OptionalTypeReference)
                {
                    error = "Nested optional types have no wire encoding";
                    return false;
                }

                if (!TryMap(optional.Element, out string innerOptional, out error))
                {
                    return false;
                }

                csharpType = innerOptional + "?";
                return true;

            case ArrayTypeReference array:
                if (array.Length < 1 || array.Length > 65535)
                {
                    error = "Array length " + Format(array.Length) + " is outside 1..65535";
                    return false;
                }

                if (array.Element is ArrayTypeReference)
                {
                    error = "Nested array types have no fixed wire encoding";
                    return false;
                }

                if (!TryMap(array.Element, out string innerArray, out error))
                {
                    return false;
                }

                csharpType = innerArray + "[]";
                return true;

            default:
                error = "The schema type kind '" + type.TypeKind + "' has no wire mapping";
                return false;
        }
    }

    /// <summary>Returns whether a named type is a struct rather than an enum.</summary>
    /// <param name="name">Schema declaration name.</param>
    /// <returns><see langword="true"/> when the name is a struct.</returns>
    internal bool IsStruct(string name)
    {
        return _structNames.Contains(name);
    }

    /// <summary>Returns the generated C# type name of an already validated type reference.</summary>
    /// <param name="type">Type reference to map.</param>
    /// <returns>The generated C# type name.</returns>
    /// <exception cref="InvalidOperationException">The type reference was not validated.</exception>
    internal string Map(TypeReference type)
    {
        if (!TryMap(type, out string csharpType, out string error))
        {
            throw new InvalidOperationException("Unsupported wire type: " + error);
        }

        return csharpType;
    }

    /// <summary>Formats a schema type reference the way the schema wrote it.</summary>
    /// <param name="type">Type reference to format.</param>
    /// <returns>Canonical schema type text.</returns>
    internal static string WireText(TypeReference type)
    {
        switch (type)
        {
            case PrimitiveTypeReference primitive:
                return PrimitiveName(primitive.Primitive);

            case NamedTypeReference named:
                return named.Name;

            case FixedStringTypeReference fixedString:
                return "fixed_string<" + Format(fixedString.Length) + ">";

            case ContentIdTypeReference contentId:
                return "content_id<" + contentId.TypeName + ">";

            case AssetIdTypeReference:
                return "asset_id";

            case OptionalTypeReference optional:
                return "optional<" + WireText(optional.Element) + ">";

            case ArrayTypeReference array:
                return "array<" + WireText(array.Element) + ", " + Format(array.Length) + ">";

            default:
                return "unknown";
        }
    }

    private static string PrimitiveCSharpType(PrimitiveKind primitive)
    {
        switch (primitive)
        {
            case PrimitiveKind.U8:
                return "byte";
            case PrimitiveKind.U16:
                return "ushort";
            case PrimitiveKind.U32:
                return "uint";
            case PrimitiveKind.U64:
                return "ulong";
            case PrimitiveKind.I8:
                return "sbyte";
            case PrimitiveKind.I16:
                return "short";
            case PrimitiveKind.I32:
                return "int";
            case PrimitiveKind.I64:
                return "long";
            case PrimitiveKind.Bool:
                return "bool";
            case PrimitiveKind.String:
                return "string";
            case PrimitiveKind.Bytes:
                return "ReadOnlyMemory<byte>";
            case PrimitiveKind.Uuid:
                return "Guid";
            case PrimitiveKind.Hash32:
                return "ContentHash";
            default:
                return "unknown";
        }
    }

    private static string PrimitiveName(PrimitiveKind primitive)
    {
        switch (primitive)
        {
            case PrimitiveKind.U8:
                return "u8";
            case PrimitiveKind.U16:
                return "u16";
            case PrimitiveKind.U32:
                return "u32";
            case PrimitiveKind.U64:
                return "u64";
            case PrimitiveKind.I8:
                return "i8";
            case PrimitiveKind.I16:
                return "i16";
            case PrimitiveKind.I32:
                return "i32";
            case PrimitiveKind.I64:
                return "i64";
            case PrimitiveKind.Bool:
                return "bool";
            case PrimitiveKind.String:
                return "string";
            case PrimitiveKind.Bytes:
                return "bytes";
            case PrimitiveKind.Uuid:
                return "uuid";
            case PrimitiveKind.Hash32:
                return "hash32";
            default:
                return "unknown";
        }
    }

    private static string Format(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
