using CryBits.Client.Events;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Spells;

/// <summary>A spell was started, cast, interrupted or learned.</summary>
public sealed record SpellRaised : ClientEvent
{
    /// <summary>Creates a spell event. <c>Detail</c> is the kind and <c>Message</c> the spell identity.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="caster">The caster or learner.</param>
    /// <param name="target">The chosen character, or empty.</param>
    /// <param name="spell">The spell identity.</param>
    /// <param name="kind">What happened.</param>
    /// <returns>The event.</returns>
    public static SpellRaised Create(
        ulong serverTick,
        EntityKey caster,
        EntityKey target,
        Guid spell,
        SpellEventKind kind
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = caster,
            Target = target,
            Kind = kind,
            SpellId = spell,
        };

    /// <summary>The spell.</summary>
    public Guid SpellId { get; init; }

    /// <summary>What happened.</summary>
    public SpellEventKind Kind { get; init; }
}
