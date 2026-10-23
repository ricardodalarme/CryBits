using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>Base type for declarations that own a body of fields and reserved ranges.</summary>
public abstract class FieldContainerDeclaration : SchemaDeclaration
{
    private readonly FieldDeclaration[] _fields;
    private readonly ReservedRange[] _ranges;

    /// <summary>Initializes a new field container declaration.</summary>
    /// <param name="name">Declared name.</param>
    /// <param name="id">Declared id, or <see langword="null"/> when absent.</param>
    /// <param name="fields">Declared fields in source order. The sequence is copied.</param>
    /// <param name="reservedRanges">Reserved ranges in source order. The sequence is copied.</param>
    /// <param name="span">Source span of the declaration keyword.</param>
    protected FieldContainerDeclaration(
        string name,
        int? id,
        IReadOnlyList<FieldDeclaration> fields,
        IReadOnlyList<ReservedRange> reservedRanges,
        SourceSpan span)
        : base(name, id, span)
    {
        if (fields is null)
        {
            throw new ArgumentNullException(nameof(fields));
        }

        if (reservedRanges is null)
        {
            throw new ArgumentNullException(nameof(reservedRanges));
        }

        _fields = new FieldDeclaration[fields.Count];
        for (int i = 0; i < fields.Count; i++)
        {
            _fields[i] = fields[i];
        }

        _ranges = new ReservedRange[reservedRanges.Count];
        for (int i = 0; i < reservedRanges.Count; i++)
        {
            _ranges[i] = reservedRanges[i];
        }
    }

    /// <inheritdoc />
    public override IReadOnlyList<FieldDeclaration> Fields => _fields;

    /// <inheritdoc />
    public override IReadOnlyList<ReservedRange> ReservedRanges => _ranges;
}
