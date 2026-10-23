namespace CryBits.Protocol.Schema.Model;

/// <summary>A <c>component</c> declaration. Components use their own id space.</summary>
public sealed class ComponentDeclaration : FieldContainerDeclaration
{
    /// <summary>Initializes a new component declaration.</summary>
    /// <param name="name">Declared name.</param>
    /// <param name="id">Declared component id, or <see langword="null"/> when absent.</param>
    /// <param name="flags">Storage and replication flags.</param>
    /// <param name="fields">Fields in source order. The sequence is copied.</param>
    /// <param name="reservedRanges">Reserved ranges in source order. The sequence is copied.</param>
    /// <param name="span">Source span of the <c>component</c> keyword.</param>
    public ComponentDeclaration(
        string name,
        int? id,
        ComponentFlags flags,
        System.Collections.Generic.IReadOnlyList<FieldDeclaration> fields,
        System.Collections.Generic.IReadOnlyList<ReservedRange> reservedRanges,
        SourceSpan span)
        : base(name, id, fields, reservedRanges, span)
    {
        Flags = flags;
    }

    /// <inheritdoc />
    public override SchemaDeclarationKind DeclarationKind => SchemaDeclarationKind.Component;

    /// <summary>Storage and replication flags.</summary>
    public ComponentFlags Flags { get; }
}
