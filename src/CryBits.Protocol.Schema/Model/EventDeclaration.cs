namespace CryBits.Protocol.Schema.Model;

/// <summary>An <c>event</c> declaration. Events occupy the shared wire id space.</summary>
public sealed class EventDeclaration : FieldContainerDeclaration
{
    /// <summary>Initializes a new event declaration.</summary>
    /// <param name="name">Declared name.</param>
    /// <param name="id">Declared wire id, or <see langword="null"/> when absent.</param>
    /// <param name="fields">Fields in source order. The sequence is copied.</param>
    /// <param name="reservedRanges">Reserved ranges in source order. The sequence is copied.</param>
    /// <param name="span">Source span of the <c>event</c> keyword.</param>
    public EventDeclaration(
        string name,
        int? id,
        System.Collections.Generic.IReadOnlyList<FieldDeclaration> fields,
        System.Collections.Generic.IReadOnlyList<ReservedRange> reservedRanges,
        SourceSpan span)
        : base(name, id, fields, reservedRanges, span)
    {
    }

    /// <inheritdoc />
    public override SchemaDeclarationKind DeclarationKind => SchemaDeclarationKind.Event;
}
