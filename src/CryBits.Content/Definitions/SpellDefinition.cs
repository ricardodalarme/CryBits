using System.Collections.Immutable;
using System.Text.RegularExpressions;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>Who a spell is aimed at.</summary>
public enum SpellTarget : byte
{
    /// <summary>The caster, or everything in the radius around them.</summary>
    Self = 0,

    /// <summary>A selected character that may be harmed.</summary>
    Enemy = 1,

    /// <summary>A selected player or the caster; with a radius, party members around them.</summary>
    Ally = 2,

    /// <summary>The way the caster faces.</summary>
    Direction = 3,
}

/// <summary>A spell that players and monsters can cast.</summary>
public sealed partial record SpellDefinition : Definition<SpellDefinition>
{
    /// <summary>The longest spell key.</summary>
    public const int MaxKeyLength = 64;

    /// <summary>The farthest a spell may reach or spread, in tiles.</summary>
    public const int MaxTiles = 32;

    private readonly string _key = string.Empty;

    /// <summary>The stable name used by effects and scripts.</summary>
    public required string Key
    {
        get => _key;
        init
        {
            if (!IsValidKey(value))
            {
                throw new ArgumentException(
                    $"Spell key '{value}' must be 1..{MaxKeyLength} lowercase letters, digits, underscores, or dots.",
                    nameof(Key));
            }

            _key = value;
        }
    }

    /// <summary>The picture on the hotbar and in the spell book.</summary>
    public AssetId Icon { get; init; } = AssetId.Empty;

    /// <summary>Spells with the same school are listed together in the spell book; empty for none.</summary>
    public string School { get; init; } = string.Empty;

    /// <summary>Who the spell is aimed at.</summary>
    public SpellTarget Target { get; init; } = SpellTarget.Enemy;

    /// <summary>How far the target may be, or how far a directed spell reaches.</summary>
    public int RangeTiles { get; init; } = 1;

    /// <summary>The area around the point of impact; zero hits one target.</summary>
    public int RadiusTiles { get; init; }

    /// <summary>The most characters one cast may affect; zero means no limit.</summary>
    public int MaxTargets { get; init; }

    /// <summary>Mana spent by a cast.</summary>
    public int ManaCost { get; init; }

    /// <summary>Health spent by a cast; a caster cannot spend their last point.</summary>
    public int HealthCost { get; init; }

    /// <summary>An item a player spends on each cast.</summary>
    public ContentId<ItemDefinition>? CostItem { get; init; }

    /// <summary>How many of <see cref="CostItem"/> a cast spends.</summary>
    public int CostItemCount { get; init; }

    /// <summary>How long the caster prepares, in ticks; zero casts at once.</summary>
    public int CastTicks { get; init; }

    /// <summary>How long before the spell can be cast again, in ticks.</summary>
    public int CooldownTicks { get; init; }

    /// <summary>Casting one spell of a group starts the cooldown of all of them; empty for none.</summary>
    public string CooldownGroup { get; init; } = string.Empty;

    /// <summary>Whether the caster may walk while preparing; otherwise a step cancels the cast.</summary>
    public bool MoveWhileCasting { get; init; }

    /// <summary>Whether taking damage cancels the cast.</summary>
    public bool InterruptedByDamage { get; init; }

    /// <summary>The level at which a player learns the spell unasked; zero means it must be taught.</summary>
    public int LearnAtLevel { get; init; }

    /// <summary>The classes that may learn the spell; empty means every class.</summary>
    public ImmutableArray<ContentId<ClassDefinition>> Classes { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>What happens to each target.</summary>
    public ImmutableArray<Effect> Effects { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>What happens to the caster.</summary>
    public ImmutableArray<Effect> CasterEffects { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>What the caster needs to cast.</summary>
    public ImmutableArray<Condition> Conditions { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>How far a projectile travels each tick, in world units; zero hits at once.</summary>
    public int ProjectileSpeed { get; init; }

    /// <summary>How many further characters a projectile passes through.</summary>
    public int ProjectilePierce { get; init; }

    /// <summary>Whether a projectile follows its target.</summary>
    public bool ProjectileHoming { get; init; }

    /// <summary>The picture of the projectile.</summary>
    public AssetId ProjectileSprite { get; init; } = AssetId.Empty;

    /// <summary>The sound of a cast.</summary>
    public AssetId CastSound { get; init; } = AssetId.Empty;

    /// <summary>The effect on the caster while the spell is being cast.</summary>
    public ContentId<VisualEffectDefinition>? CastingVisual { get; init; }

    /// <summary>The effect on the caster when the spell goes off.</summary>
    public ContentId<VisualEffectDefinition>? CastVisual { get; init; }

    /// <summary>The effect that trails a projectile.</summary>
    public ContentId<VisualEffectDefinition>? ProjectileVisual { get; init; }

    /// <summary>The effect where the spell lands: on whom it hits, or where a projectile ends.</summary>
    public ContentId<VisualEffectDefinition>? ImpactVisual { get; init; }

    /// <summary>Whether a text is a usable spell key.</summary>
    public static bool IsValidKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && key.Length <= MaxKeyLength && KeyPattern().IsMatch(key);

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex KeyPattern();
}
