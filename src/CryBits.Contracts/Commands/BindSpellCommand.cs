using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Commands;

/// <summary>Asks to put a known spell on a hotbar position.</summary>
public readonly record struct BindSpellCommand
{
    /// <summary>Creates the request.</summary>
    /// <param name="actor">The player.</param>
    /// <param name="sequence">The command sequence.</param>
    /// <param name="hotbarSlot">The hotbar position.</param>
    /// <param name="spellId">The spell.</param>
    public BindSpellCommand(EntityHandle actor, uint sequence, int hotbarSlot, ContentId<SpellDefinition> spellId)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(hotbarSlot, HotbarState.Capacity, nameof(hotbarSlot));
        CommandGuard.NonEmpty(spellId, nameof(spellId));

        Actor = actor;
        Sequence = sequence;
        HotbarSlot = hotbarSlot;
        SpellId = spellId;
    }

    /// <summary>The player.</summary>
    public EntityHandle Actor { get; }

    /// <summary>The command sequence.</summary>
    public uint Sequence { get; }

    /// <summary>The hotbar position.</summary>
    public int HotbarSlot { get; }

    /// <summary>The spell.</summary>
    public ContentId<SpellDefinition> SpellId { get; }
}
