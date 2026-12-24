using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.ComponentModel;

namespace CryBits.Content.Definitions;

/// <summary>Where on a character a part of a visual effect sits.</summary>
public enum VisualEffectAnchor : byte
{
    /// <summary>On the ground the character stands on.</summary>
    Feet = 0,

    /// <summary>In the middle of the body.</summary>
    Center = 1,

    /// <summary>Above the head.</summary>
    Head = 2,
}

/// <summary>
/// Something a player sees and hears when a thing happens: a burst of sparks, a puff of dust, a healing
/// shimmer. It is only for show and never changes the game.
/// </summary>
public sealed record VisualEffectDefinition : Definition<VisualEffectDefinition>
{
    /// <summary>The most groups of particles one effect holds.</summary>
    public const int MaxParticleGroups = 4;

    /// <summary>The most particles one effect has alive at once.</summary>
    public const int MaxAliveParticles = 400;

    private readonly ImmutableArray<VisualEffectParticles> _particles = [];

    /// <summary>The groups of particles.</summary>
    public ImmutableArray<VisualEffectParticles> Particles
    {
        get => _particles;
        init => _particles = ContentArrays.Normalize(value);
    }

    /// <summary>The sound played with the effect.</summary>
    [Description("A sound that plays once with the effect.")]
    public AssetId? Sound { get; init; }

    /// <summary>How long after the start the sound plays.</summary>
    [DisplayName("Sound delay (ms)")]
    [Description("How long after the effect starts the sound plays, in thousandths of a second.")]
    public int SoundDelayMs { get; init; }

    /// <summary>How long the whole effect is on screen, in milliseconds.</summary>
    public int DurationMs
    {
        get
        {
            var longest = 0;
            foreach (var group in Particles)
            {
                longest = Math.Max(longest, group.StartMs + group.EmitMs + group.LifeMs);
            }

            return longest;
        }
    }
}

/// <summary>One group of small pieces that fly together: sparks, dust, drops, smoke.</summary>
public sealed record VisualEffectParticles
{
    /// <summary>The most pieces one group starts.</summary>
    public const int MaxCount = 200;

    /// <summary>The longest a group may wait before it starts, in milliseconds.</summary>
    public const int MaxStartMs = 10_000;

    /// <summary>The longest a group may keep starting pieces, in milliseconds.</summary>
    public const int MaxEmitMs = 5_000;

    /// <summary>The shortest a piece may live, in milliseconds.</summary>
    public const int MinLifeMs = 50;

    /// <summary>The longest a piece may live, in milliseconds.</summary>
    public const int MaxLifeMs = 5_000;

    /// <summary>The largest start area and offset, in art pixels.</summary>
    public const int MaxDistance = 128;

    /// <summary>The fastest a piece may move or be pulled, in art pixels per second.</summary>
    public const int MaxSpeed = 1_000;

    /// <summary>The largest side of a piece, in art pixels.</summary>
    public const int MaxSize = 64;

    /// <summary>The picture of one piece, or <see langword="null"/> for a flat square.</summary>
    public AssetId? Picture { get; init; }

    /// <summary>Where on the character the pieces start.</summary>
    public VisualEffectAnchor Anchor { get; init; } = VisualEffectAnchor.Center;

    /// <summary>How far right of the anchor they start, in art pixels.</summary>
    public int OffsetX { get; init; }

    /// <summary>How far below the anchor they start, in art pixels.</summary>
    public int OffsetY { get; init; }

    /// <summary>How long after the effect starts, in milliseconds.</summary>
    public int StartMs { get; init; }

    /// <summary>How long new pieces keep appearing; zero makes them all at once.</summary>
    public int EmitMs { get; init; }

    /// <summary>How many pieces there are.</summary>
    public int Count { get; init; } = 20;

    /// <summary>How long each piece lives, in milliseconds.</summary>
    public int LifeMs { get; init; } = 600;

    /// <summary>How far from the start point a piece may appear, in art pixels.</summary>
    public int AreaRadius { get; init; }

    /// <summary>The direction the pieces fly, in degrees: 0 is right, 90 down, 270 up.</summary>
    public int Direction { get; init; }

    /// <summary>How wide the fan of directions is, in degrees; 360 flies every way.</summary>
    public int Spread { get; init; } = 360;

    /// <summary>How fast the pieces start, in art pixels per second.</summary>
    public int Speed { get; init; } = 40;

    /// <summary>The pull downwards in art pixels per second each second; negative makes them rise.</summary>
    public int Gravity { get; init; }

    /// <summary>The side of a new piece, in art pixels.</summary>
    public int SizeStart { get; init; } = 2;

    /// <summary>The side of a piece at the end of its life, in art pixels.</summary>
    public int SizeEnd { get; init; } = 1;

    /// <summary>The colour of a new piece.</summary>
    public LookTint ColorStart { get; init; } = LookTint.White;

    /// <summary>The colour at the end of its life; a see-through colour fades away.</summary>
    public LookTint ColorEnd { get; init; } = new(255, 255, 255, 0);

    /// <summary>Whether living pieces move with the character instead of staying where they started.</summary>
    public bool Follows { get; init; }
}
