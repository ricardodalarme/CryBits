using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Contracts.Spells;

/// <summary>What happened to a spell. Values are sent to clients: only append.</summary>
public enum SpellEventKind : byte
{
    /// <summary>The caster began preparing it.</summary>
    Started = 0,

    /// <summary>It went off.</summary>
    Cast = 1,

    /// <summary>The preparation was broken.</summary>
    Interrupted = 2,

    /// <summary>A character learned it.</summary>
    Learned = 3,
}

/// <summary>A spell was started, cast, interrupted or learned.</summary>
/// <param name="Caster">The caster or learner.</param>
/// <param name="Target">The chosen character, or none.</param>
/// <param name="SpellId">The spell.</param>
/// <param name="Kind">What happened.</param>
/// <param name="Tick">When.</param>
[Event("rpg.spell")]
public readonly partial record struct SpellEvent(
    EntityHandle Caster,
    EntityHandle Target,
    ContentId<SpellDefinition> SpellId,
    SpellEventKind Kind,
    Tick Tick);
