using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Model;

/// <summary>An <c>enum</c> declaration.</summary>
public sealed class EnumDeclaration : SchemaDeclaration
{
    private readonly EnumMember[] _members;

    /// <summary>Initializes a new enum declaration.</summary>
    /// <param name="name">Declared name.</param>
    /// <param name="members">Members in source order. The sequence is copied.</param>
    /// <param name="span">Source span of the <c>enum</c> keyword.</param>
    public EnumDeclaration(string name, IReadOnlyList<EnumMember> members, SourceSpan span)
        : base(name, null, span)
    {
        if (members is null)
        {
            throw new ArgumentNullException(nameof(members));
        }

        _members = new EnumMember[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            _members[i] = members[i];
        }
    }

    /// <inheritdoc />
    public override SchemaDeclarationKind DeclarationKind => SchemaDeclarationKind.Enum;

    /// <summary>Members in source order.</summary>
    public IReadOnlyList<EnumMember> Members => _members;
}
