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
