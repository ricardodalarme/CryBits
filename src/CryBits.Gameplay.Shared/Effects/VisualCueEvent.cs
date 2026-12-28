using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Effects;

/// <summary>A visual effect should be shown. It is only for show.</summary>
/// <param name="Entity">The character it is on, or none for a place.</param>
/// <param name="Visual">The effect.</param>
/// <param name="Map">The map.</param>
/// <param name="At">Where it happened.</param>
/// <param name="Tick">When.</param>
/// <param name="Source">The character who caused it, where a beam starts, or none.</param>
/// <param name="OnBlow">Whether it waits for the swing of <paramref name="Source"/> to land.</param>
/// <param name="Swing">Whether it is the swing of a weapon, which its own player has already seen.</param>
[Event("rpg.visual_cue")]
public readonly partial record struct VisualCueEvent(
    EntityHandle Entity,
    ContentId<VisualEffectDefinition> Visual,
    MapId Map,
    WorldPosition At,
    Tick Tick,
    EntityHandle Source = default,
    bool OnBlow = false,
    bool Swing = false
);
