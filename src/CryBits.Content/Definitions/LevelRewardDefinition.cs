using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// Rewards granted automatically when a character reaches a specific level.
/// </summary>
public sealed record LevelRewardDefinition
{
    private readonly ImmutableArray<Effect> _effects = [];

    /// <summary>The level at which the reward is granted. Must be at least 2.</summary>
    public required int Level { get; init; }

    /// <summary>Bonus unspent stat points granted on top of the per-level amount.</summary>
    public int StatPoints { get; init; }

    /// <summary>Effects applied to the character when the level is reached.</summary>
    public ImmutableArray<Effect> Effects
    {
        get => _effects;
        init => _effects = ContentArrays.Normalize(value);
    }
}
