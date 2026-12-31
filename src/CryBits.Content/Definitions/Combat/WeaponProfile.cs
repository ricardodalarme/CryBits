using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Combat;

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

    /// <summary>Only the character aimed at, within reach.</summary>
    Target = 4,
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
    [Form(
        "Shape",
        "Arc hits in front, Line thrusts straight, Circle hits all around, Target hits one aimed foe, Projectile shoots."
    )]
    public WeaponShape Shape { get; init; }

    /// <summary>How far the swing or the shot reaches, in tiles.</summary>
    [Form("Reach", "How far the swing or the shot reaches.", Min = 1, Unit = FormUnit.Tiles)]
    public int RangeTiles { get; init; } = 1;

    /// <summary>Ticks from the swing starting until the blow lands; zero uses the game's rule.</summary>
    [Form("Wind-up", "Time before the blow lands. Zero uses the game rule.", Min = 0, Unit = FormUnit.Ticks)]
    public int WindUpTicks { get; init; }

    /// <summary>Ticks the hit phase lasts, with the blow landing on its first tick; zero uses the game's rule.</summary>
    [Form(
        "Hit",
        "How long the hit lasts; the blow lands at its start. Zero uses the game rule.",
        Min = 0,
        Unit = FormUnit.Ticks
    )]
    public int HitTicks { get; init; }

    /// <summary>Ticks after the hit before another attack may start; zero uses the game's rule.</summary>
    [Form(
        "Recovery",
        "Time after the hit before another attack. Zero uses the game rule.",
        Min = 0,
        Unit = FormUnit.Ticks
    )]
    public int RecoveryTicks { get; init; }

    /// <summary>The most characters one swing may hit; zero means no limit.</summary>
    [Form("Most targets", "How many one swing may hit. Zero means no limit.", Min = 0)]
    public int MaxTargets { get; init; }

    /// <summary>The share of the normal damage each hit deals, in percent.</summary>
    [Form("Damage (percent)", "The share of the normal damage each hit deals.", Min = 1)]
    public int DamagePercent { get; init; } = 100;

    /// <summary>How far a shot travels each tick, in world units; only for a projectile.</summary>
    [Form("Shot speed", "How fast a shot travels. Only for Projectile.", Min = 0, Unit = FormUnit.Speed)]
    public int ProjectileSpeed { get; init; }

    /// <summary>The picture of the shot.</summary>
    [Form("Shot picture", "The picture of the shot. Empty draws a plain arrow shaft.", Asset = AssetFamily.Image)]
    public AssetId ProjectileSprite { get; init; } = AssetId.Empty;

    /// <summary>The sound of an attack; empty uses the game's swing sound.</summary>
    [Form("Attack sound", "The sound of an attack. Empty uses the swing sound of the game.", Asset = AssetFamily.Audio)]
    public AssetId SwingSound { get; init; } = AssetId.Empty;

    /// <summary>The effect on the attacker when it swings or shoots.</summary>
    [Form("Attack effect", "Plays on the attacker at every attack.")]
    public ContentId<VisualEffectDefinition>? SwingVisual { get; init; }

    /// <summary>The effect that trails a shot.</summary>
    [Form("Shot effect", "Trails the shot.")]
    public ContentId<VisualEffectDefinition>? ProjectileVisual { get; init; }

    /// <summary>The effect on whom the attack hits, or where a shot ends.</summary>
    [Form("Hit effect", "Plays on whom the attack hits, or where a shot ends.")]
    public ContentId<VisualEffectDefinition>? ImpactVisual { get; init; }
}
