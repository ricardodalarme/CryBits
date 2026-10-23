using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>An immutable parsed schema document.</summary>
public sealed class SchemaDocument
{
    /// <summary>Initializes a new document.</summary>
    /// <param name="package">Optional dotted package name, or <see langword="null"/> when absent.</param>
    /// <param name="declarations">Declarations in source order. The sequence is copied.</param>
    public SchemaDocument(string? package, IReadOnlyList<SchemaDeclaration> declarations)
    {
        if (declarations is null)
        {
            throw new ArgumentNullException(nameof(declarations));
        }

        Package = package;
        var copy = new SchemaDeclaration[declarations.Count];
        for (int i = 0; i < declarations.Count; i++)
        {
            copy[i] = declarations[i];
        }

        Declarations = copy;
    }

    /// <summary>Dotted package name, or <see langword="null"/> when the schema has no package clause.</summary>
    public string? Package { get; }

    /// <summary>Declarations in source order.</summary>
    public IReadOnlyList<SchemaDeclaration> Declarations { get; }
}
