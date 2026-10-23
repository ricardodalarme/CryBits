using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>Base type for every schema declaration.</summary>
public abstract class SchemaDeclaration
{
    private static readonly FieldDeclaration[] NoFields = Array.Empty<FieldDeclaration>();
    private static readonly ReservedRange[] NoRanges = Array.Empty<ReservedRange>();

    /// <summary>Initializes a new declaration.</summary>
    /// <param name="name">Declared name.</param>
    /// <param name="id">Declared id, or <see langword="null"/> when the declaration has no id.</param>
    /// <param name="span">Source span of the declaration keyword.</param>
    protected SchemaDeclaration(string name, int? id, SourceSpan span)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Id = id;
        Span = span;
    }

    /// <summary>Declared name.</summary>
    public string Name { get; }

    /// <summary>Declared id, or <see langword="null"/> when the declaration has no id.</summary>
    public int? Id { get; }

    /// <summary>Source span of the declaration keyword.</summary>
    public SourceSpan Span { get; }

    /// <summary>The kind of this declaration.</summary>
    public abstract SchemaDeclarationKind DeclarationKind { get; }

    /// <summary>Declared fields in source order. Empty for enums.</summary>
    public virtual IReadOnlyList<FieldDeclaration> Fields => NoFields;

    /// <summary>Declared reserved ranges in source order. Empty for enums.</summary>
    public virtual IReadOnlyList<ReservedRange> ReservedRanges => NoRanges;

    /// <summary>Returns the declaration kind and name.</summary>
    /// <returns>A deterministic identifying string.</returns>
    public override string ToString()
    {
        return DeclarationKind + " " + Name;
    }
}
