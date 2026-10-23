namespace CryBits.Protocol.Schema.Model;

/// <summary>A <c>message</c> declaration. Messages occupy the shared wire id space.</summary>
public sealed class MessageDeclaration : FieldContainerDeclaration
{
    /// <summary>Initializes a new message declaration.</summary>
    /// <param name="name">Declared name.</param>
    /// <param name="id">Declared wire id, or <see langword="null"/> when absent.</param>
    /// <param name="channel">Routing channel.</param>
    /// <param name="fields">Fields in source order. The sequence is copied.</param>
    /// <param name="reservedRanges">Reserved ranges in source order. The sequence is copied.</param>
    /// <param name="span">Source span of the <c>message</c> keyword.</param>
    public MessageDeclaration(
        string name,
        int? id,
        ChannelKind channel,
        System.Collections.Generic.IReadOnlyList<FieldDeclaration> fields,
        System.Collections.Generic.IReadOnlyList<ReservedRange> reservedRanges,
        SourceSpan span)
        : base(name, id, fields, reservedRanges, span)
    {
        Channel = channel;
    }

    /// <inheritdoc />
    public override SchemaDeclarationKind DeclarationKind => SchemaDeclarationKind.Message;

    /// <summary>Routing channel.</summary>
    public ChannelKind Channel { get; }
}
