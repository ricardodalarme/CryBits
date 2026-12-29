using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Client.World;

/// <summary>A visual effect to show.</summary>
public sealed record VisualCueRaised : ClientEvent
{
    /// <summary>Creates a visual cue.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The character it is on, or empty for a place.</param>
    /// <param name="visual">The effect.</param>
    /// <param name="at">Where it happens.</param>
    /// <param name="source">The character who caused it, where a beam starts.</param>
    /// <param name="onBlow">Whether it waits for the swing of <paramref name="source"/> to land.</param>
    /// <param name="swing">Whether it is the swing of a weapon.</param>
    /// <returns>The event.</returns>
    public static VisualCueRaised Create(
        ulong serverTick,
        EntityKey entity,
        ContentId<VisualEffectDefinition> visual,
        WorldPosition at,
        EntityKey source = default,
        bool onBlow = false,
        bool swing = false
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Target = source,
            Visual = visual,
            At = at,
            OnBlow = onBlow,
            Swing = swing,
        };

    /// <summary>The visual effect.</summary>
    public ContentId<VisualEffectDefinition> Visual { get; init; }

    /// <summary>Where the effect happens.</summary>
    public WorldPosition At { get; init; }

    /// <summary>Whether the cue waits for the swing of its source to land.</summary>
    public bool OnBlow { get; init; }

    /// <summary>Whether the cue is the swing of a weapon.</summary>
    public bool Swing { get; init; }
}
