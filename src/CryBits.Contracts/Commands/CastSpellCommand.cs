using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Commands;

/// <summary>Asks to cast a known spell.</summary>
public readonly record struct CastSpellCommand
{
    /// <summary>Creates the request.</summary>
    /// <param name="actor">The caster.</param>
    /// <param name="sequence">The command sequence.</param>
    /// <param name="spellId">The spell.</param>
    /// <param name="target">The chosen character, or none.</param>
    public CastSpellCommand(EntityHandle actor, uint sequence, ContentId<SpellDefinition> spellId, EntityHandle target)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.NonEmpty(spellId, nameof(spellId));

        Actor = actor;
        Sequence = sequence;
        SpellId = spellId;
        Target = target;
    }

    /// <summary>The caster.</summary>
    public EntityHandle Actor { get; }

    /// <summary>The command sequence.</summary>
    public uint Sequence { get; }

    /// <summary>The spell.</summary>
    public ContentId<SpellDefinition> SpellId { get; }

    /// <summary>The chosen character, or none.</summary>
    public EntityHandle Target { get; }
}
