using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>What a swing of a weapon reaches.</summary>
public enum WeaponShape : byte
{
    /// <summary>Everyone in front, within 60 degrees of the facing.</summary>
    Arc = 0,

    /// <summary>Everyone in a narrow row straight ahead.</summary>
    Line = 1,

    /// <summary>Everyone around the wielder.</summary>
    Circle = 2,

    /// <summary>A shot that flies and hits the first opponent in its way.</summary>
    Projectile = 3,
}

/// <summary>
/// How attacks with a weapon reach and how fast they are. A weapon without one, and bare hands, use the
/// game's combat rules.
/// </summary>
public sealed record WeaponProfile
{
    /// <summary>The farthest a weapon may reach, in tiles.</summary>
    public const int MaxTiles = 32;

    /// <summary>What a swing reaches.</summary>
    public WeaponShape Shape { get; init; }

    /// <summary>How far the swing or the shot reaches, in tiles.</summary>
    public int RangeTiles { get; init; } = 1;

    /// <summary>Ticks between two attacks; zero uses the game's rule.</summary>
    public int AttackTicks { get; init; }

    /// <summary>The most characters one swing may hit; zero means no limit.</summary>
    public int MaxTargets { get; init; }

    /// <summary>The share of the normal damage each hit deals, in percent.</summary>
    public int DamagePercent { get; init; } = 100;

    /// <summary>How far a shot travels each tick, in world units; only for a projectile.</summary>
    public int ProjectileSpeed { get; init; }

    /// <summary>The picture of the shot.</summary>
    public AssetId ProjectileSprite { get; init; } = AssetId.Empty;

    /// <summary>The sound of an attack; empty uses the game's swing sound.</summary>
    public AssetId SwingSound { get; init; } = AssetId.Empty;

    /// <summary>The effect on the attacker when it swings or shoots.</summary>
    public ContentId<VisualEffectDefinition>? SwingVisual { get; init; }

    /// <summary>The effect that trails a shot.</summary>
    public ContentId<VisualEffectDefinition>? ProjectileVisual { get; init; }

    /// <summary>The effect on whom the attack hits, or where a shot ends.</summary>
    public ContentId<VisualEffectDefinition>? ImpactVisual { get; init; }
}
