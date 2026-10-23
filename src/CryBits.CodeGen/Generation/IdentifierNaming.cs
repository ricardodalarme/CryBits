using System;
using System.Collections.Generic;
using System.Text;

namespace CryBits.CodeGen.Generation;

/// <summary>Deterministic identifier and text helpers shared by the emitters.</summary>
internal static class IdentifierNaming
{
    private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while",
    };

    /// <summary>
    /// Member names the generated payload structs own. A schema field whose Pascal
    /// case form is one of these would produce a duplicate member.
    /// </summary>
    private static readonly HashSet<string> ReservedPayloadMembers = new HashSet<string>(StringComparer.Ordinal)
    {
        "Equals",
        "Finalize",
        "GetHashCode",
        "GetType",
        "MemberwiseClone",
        "ProtocolWire",
        "ReadFrom",
        "ReadFromCore",
        "ReferenceEquals",
        "ToString",
        "WriteTo",
    };

    /// <summary>
    /// Names the CLR gives <see cref="object"/> and that a generated
    /// <c>MessageIds</c> constant would hide.
    /// </summary>
    private static readonly HashSet<string> ReservedMessageIdConstants = new HashSet<string>(StringComparer.Ordinal)
    {
        "Equals",
        "Finalize",
        "GetHashCode",
        "GetType",
        "MemberwiseClone",
        "ReferenceEquals",
        "ToString",
    };

    /// <summary>Returns whether a name is a C# keyword.</summary>
    /// <param name="name">Candidate identifier.</param>
    /// <returns><see langword="true"/> when the name is a reserved C# keyword.</returns>
    internal static bool IsKeyword(string name)
    {
        return Keywords.Contains(name);
    }

    /// <summary>Returns whether a message name would hide a member of <see cref="object"/>.</summary>
    /// <param name="name">Message name as declared by the schema.</param>
    /// <returns>
    /// <see langword="true"/> when the generated <c>MessageIds</c> constant would
    /// hide an inherited <see cref="object"/> member.
    /// </returns>
    internal static bool IsReservedMessageIdConstant(string name)
    {
        return ReservedMessageIdConstants.Contains(name);
    }

    /// <summary>Returns whether a name is a usable C# identifier declared by the schema.</summary>
    /// <param name="name">Candidate identifier.</param>
    /// <returns>
    /// <see langword="true"/> when the name starts with an ASCII letter or underscore,
    /// continues with ASCII letters, digits, or underscores, and is not a keyword.
    /// </returns>
    internal static bool IsValidDeclarationName(string name)
    {
        if (string.IsNullOrEmpty(name) || IsKeyword(name))
        {
            return false;
        }

        for (int i = 0; i < name.Length; i++)
        {
            char current = name[i];
            bool valid = current == '_'
                || (current >= 'a' && current <= 'z')
                || (current >= 'A' && current <= 'Z')
                || (i > 0 && current >= '0' && current <= '9');
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns whether a property name collides with a generated payload member.</summary>
    /// <param name="propertyName">Generated property name.</param>
    /// <returns><see langword="true"/> when the member name is reserved.</returns>
    internal static bool IsReservedPayloadMember(string propertyName)
    {
        return ReservedPayloadMembers.Contains(propertyName);
    }

    /// <summary>Converts a snake_case schema field name to PascalCase.</summary>
    /// <param name="name">Schema field name.</param>
    /// <returns>A C# identifier safe for a property name.</returns>
    internal static string ToPascalCase(string name)
    {
        var builder = new StringBuilder(name.Length);
        bool upperNext = true;
        for (int i = 0; i < name.Length; i++)
        {
            char current = name[i];
            if (current == '_')
            {
                upperNext = true;
                continue;
            }

            builder.Append(upperNext ? char.ToUpperInvariant(current) : current);
            upperNext = false;
        }

        return builder.Length == 0 ? "Value" : builder.ToString();
    }

    /// <summary>Converts a PascalCase name to a camelCase parameter name.</summary>
    /// <param name="name">PascalCase identifier.</param>
    /// <returns>A C# identifier safe for a parameter name.</returns>
    internal static string ToCamelCase(string name)
    {
        if (name.Length == 0)
        {
            return "value";
        }

        string camel = char.ToLowerInvariant(name[0]) + name.Substring(1);
        return Escape(camel);
    }

    /// <summary>Escapes a C# keyword as a verbatim identifier.</summary>
    /// <param name="identifier">Candidate identifier.</param>
    /// <returns>The identifier, prefixed with <c>@</c> when it is a keyword.</returns>
    internal static string Escape(string identifier)
    {
        return Keywords.Contains(identifier) ? "@" + identifier : identifier;
    }

    /// <summary>Escapes XML-sensitive characters for use inside a documentation comment.</summary>
    /// <param name="text">Text to escape.</param>
    /// <returns>Text safe to embed in an XML documentation comment.</returns>
    internal static string EscapeXml(string text)
    {
        return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }
}
