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

    /// <summary>
    /// Stretched between the one who did it and the one it happens to, such as lightning or a life drain.
    /// Nothing is drawn when they are the same or the first cannot be seen.
    /// </summary>
    Beam = 3,
}

/// <summary>How a part of a visual effect is layered with the world.</summary>
public enum VisualEffectDepth : byte
{
    /// <summary>In front of the character.</summary>
    Front = 0,

    /// <summary>Behind the character.</summary>
    Behind = 1,

    /// <summary>On the ground, under everyone.</summary>
    Ground = 2,
}

/// <summary>What an effect is worth keeping when there are too many to draw.</summary>
public enum VisualEffectPriority : byte
{
    /// <summary>Everyday things such as dust; the first to go.</summary>
    Low = 0,

    /// <summary>Most effects.</summary>
    Normal = 1,

    /// <summary>Things a player should not miss; the last to go.</summary>
    High = 2,
}

/// <summary>A thing that happens in every game, on which an effect can play without being asked.</summary>
public enum VisualEffectMoment : byte
{
    /// <summary>Only where the effect is chosen.</summary>
    None = 0,

    /// <summary>A character gains a level.</summary>
    LevelUp = 1,

    /// <summary>A character dies.</summary>
    Death = 2,

    /// <summary>A character is healed.</summary>
    Heal = 3,

    /// <summary>A critical hit lands.</summary>
    Critical = 4,

    /// <summary>A hit is blocked.</summary>
    Block = 5,

    /// <summary>An attack misses or is dodged.</summary>
    Miss = 6,

    /// <summary>A character picks something up.</summary>
    PickUp = 7,

    /// <summary>A character appears after death or a warp.</summary>
    Appear = 8,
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

    /// <summary>The most animated pictures one effect holds.</summary>
    public const int MaxPictures = 4;

    private readonly ImmutableArray<VisualEffectPicture> _pictures = [];
    private readonly ImmutableArray<VisualEffectParticles> _particles = [];

    /// <summary>The animated pictures.</summary>
    public ImmutableArray<VisualEffectPicture> Pictures
    {
        get => _pictures;
        init => _pictures = ContentArrays.Normalize(value);
    }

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

    /// <summary>The widest light, in tiles.</summary>
    public const int MaxLightRadius = 16;

    /// <summary>The longest a light, flash or shake may last, in milliseconds.</summary>
    public const int MaxPulseMs = 10_000;

    /// <summary>The strongest shake, in art pixels.</summary>
    public const int MaxShakePixels = 8;

    /// <summary>The faintest flash, in percent.</summary>
    public const int MinFlashOpacity = 5;

    /// <summary>The longest a hit may stop, in milliseconds.</summary>
    public const int MaxHitStopMs = 100;

    /// <summary>The farthest a hit may push a character, in art pixels.</summary>
    public const int MaxPushPixels = 8;

    /// <summary>The longest a character may flash, in milliseconds.</summary>
    public const int MaxVictimFlashMs = 500;

    /// <summary>What also makes the effect play, without being chosen anywhere.</summary>
    public VisualEffectMoment Moment { get; init; }

    /// <summary>
    /// How long the two characters stand still when the effect hits one of them, in milliseconds. Only the
    /// picture stops, never the game.
    /// </summary>
    public int HitStopMs { get; init; }

    /// <summary>How far the character it happens to is knocked in the picture, in art pixels.</summary>
    public int PushPixels { get; init; }

    /// <summary>How long the character it happens to flashes white, in milliseconds.</summary>
    public int VictimFlashMs { get; init; }

    /// <summary>What is kept when there are too many effects to draw.</summary>
    public VisualEffectPriority Priority { get; init; } = VisualEffectPriority.Normal;

    /// <summary>The strongest flash, in percent.</summary>
    public const int MaxFlashOpacity = 60;

    /// <summary>How far the light of the effect reaches, in tiles; zero for none. It shows in the dark.</summary>
    public int LightRadius { get; init; }

    /// <summary>The colour of the light.</summary>
    public LookTint LightColor { get; init; } = new(255, 168, 82);

    /// <summary>How long after the start the light comes on, in milliseconds.</summary>
    public int LightStartMs { get; init; }

    /// <summary>How long the light stays, in milliseconds.</summary>
    public int LightMs { get; init; } = 400;

    /// <summary>Whether the light flickers like fire.</summary>
    public bool LightFlickers { get; init; }

    /// <summary>How far the screen of the player it happens to shakes, in art pixels; zero for none.</summary>
    public int ShakePixels { get; init; }

    /// <summary>How long the shake takes to die down, in milliseconds.</summary>
    public int ShakeMs { get; init; } = 200;

    /// <summary>How strongly the screen of the player it happens to flashes, in percent; zero for none.</summary>
    public int FlashOpacity { get; init; }

    /// <summary>The colour of the flash.</summary>
    public LookTint FlashColor { get; init; } = LookTint.White;

    /// <summary>How long the flash takes to fade, in milliseconds.</summary>
    public int FlashMs { get; init; } = 200;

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

            foreach (var picture in Pictures)
            {
                longest = Math.Max(longest, picture.StartMs + picture.ShownMs);
            }

            longest = Math.Max(longest, LightRadius > 0 ? LightStartMs + LightMs : 0);
            longest = Math.Max(longest, ShakePixels > 0 ? ShakeMs : 0);
            longest = Math.Max(longest, FlashOpacity > 0 ? FlashMs : 0);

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

    /// <summary>
    /// Whether the direction and the offset turn with the character: what is set here is what a character
    /// facing right gets.
    /// </summary>
    public bool Turns { get; init; }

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

    /// <summary>Whether the pieces brighten what is behind them, like fire and magic.</summary>
    public bool Additive { get; init; }

    /// <summary>In front of the character, behind it, or on the ground.</summary>
    public VisualEffectDepth Depth { get; init; }

    /// <summary>Whether the pieces stay bright at night.</summary>
    public bool GlowsInDark { get; init; }
}

/// <summary>
/// An animated picture: one image cut into a grid of frames, played left to right and top to bottom.
/// </summary>
public sealed record VisualEffectPicture
{
    /// <summary>The most frames across or down.</summary>
    public const int MaxGrid = 64;

    /// <summary>The shortest time one frame shows, in milliseconds.</summary>
    public const int MinFrameMs = 16;

    /// <summary>The longest time one frame shows, in milliseconds.</summary>
    public const int MaxFrameMs = 1_000;

    /// <summary>The longest a picture stays, in milliseconds.</summary>
    public const int MaxDurationMs = 10_000;

    /// <summary>The smallest size, in percent of the art.</summary>
    public const int MinScalePercent = 10;

    /// <summary>The largest size, in percent of the art.</summary>
    public const int MaxScalePercent = 800;

    /// <summary>The image holding the frames.</summary>
    public AssetId Picture { get; init; }

    /// <summary>How many frames across the image.</summary>
    public int Columns { get; init; } = 1;

    /// <summary>How many frames down the image.</summary>
    public int Rows { get; init; } = 1;

    /// <summary>How long each frame shows, in milliseconds.</summary>
    public int FrameMs { get; init; } = 80;

    /// <summary>How long after the effect starts, in milliseconds.</summary>
    public int StartMs { get; init; }

    /// <summary>How long it stays, repeating the frames; zero plays the frames once.</summary>
    public int DurationMs { get; init; }

    /// <summary>
    /// Whether the picture and its offset turn with the character: draw it for a character facing right.
    /// </summary>
    public bool Turns { get; init; }

    /// <summary>Where on the character its middle is.</summary>
    public VisualEffectAnchor Anchor { get; init; } = VisualEffectAnchor.Center;

    /// <summary>How far right of the anchor, in art pixels.</summary>
    public int OffsetX { get; init; }

    /// <summary>How far below the anchor, in art pixels.</summary>
    public int OffsetY { get; init; }

    /// <summary>The size in percent of the art.</summary>
    public int ScalePercent { get; init; } = 100;

    /// <summary>The colour multiplied into the picture.</summary>
    public LookTint Tint { get; init; } = LookTint.White;

    /// <summary>Whether it brightens what is behind it, like fire and magic.</summary>
    public bool Additive { get; init; }

    /// <summary>In front of the character, behind it, or on the ground.</summary>
    public VisualEffectDepth Depth { get; init; }

    /// <summary>Whether it stays bright at night.</summary>
    public bool GlowsInDark { get; init; }

    /// <summary>Whether it moves with the character instead of staying where it started.</summary>
    public bool Follows { get; init; } = true;

    /// <summary>How long it is on screen once it starts, in milliseconds.</summary>
    public int ShownMs => DurationMs > 0
        ? DurationMs
        : Math.Max(1, Columns) * Math.Max(1, Rows) * Math.Max(1, FrameMs);
}
