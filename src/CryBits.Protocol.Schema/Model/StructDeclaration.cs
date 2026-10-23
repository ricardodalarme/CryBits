namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// A <c>struct</c> declaration. Structs have no wire id: they are embedded by
/// value inside messages, components, commands, events, and other structs.
/// </summary>
public sealed class StructDeclaration : FieldContainerDeclaration
{
    /// <summary>Initializes a new struct declaration.</summary>
    /// <param name="name">Declared name.</param>
    /// <param name="fields">Fields in source order. The sequence is copied.</param>
    /// <param name="reservedRanges">Reserved ranges in source order. The sequence is copied.</param>
    /// <param name="span">Source span of the <c>struct</c> keyword.</param>
    public StructDeclaration(
        string name,
        System.Collections.Generic.IReadOnlyList<FieldDeclaration> fields,
        System.Collections.Generic.IReadOnlyList<ReservedRange> reservedRanges,
        SourceSpan span)
        : base(name, null, fields, reservedRanges, span)
    {
    }

    /// <inheritdoc />
    public override SchemaDeclarationKind DeclarationKind => SchemaDeclarationKind.Struct;
}
