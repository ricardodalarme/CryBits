using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Rendering.Views;

/// <summary>A known spell and the tick it can be cast again.</summary>
/// <param name="Spell">The spell.</param>
/// <param name="ReadyAtTick">The tick the cooldown ends.</param>
public readonly record struct KnownSpellView(ContentId<SpellDefinition> Spell, long ReadyAtTick);

/// <summary>The local player's known spells, in the order they were learned.</summary>
public sealed class SpellbookView : IEquatable<SpellbookView>
{
    /// <summary>Creates a view from known spells.</summary>
    public SpellbookView(ImmutableArray<KnownSpellView> spells) => Spells = spells.IsDefault ? [] : spells;

    /// <summary>A book with no spells.</summary>
    public static SpellbookView Empty { get; } = new([]);

    /// <summary>The known spells.</summary>
    public ImmutableArray<KnownSpellView> Spells { get; }

    /// <inheritdoc />
    public bool Equals(SpellbookView? other) => other is not null && Spells.AsSpan().SequenceEqual(other.Spells.AsSpan());

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SpellbookView);

    /// <inheritdoc />
    public override int GetHashCode() => Spells.Length;
}

/// <summary>A projectile in flight, in world units.</summary>
/// <param name="Spell">The spell that threw it.</param>
/// <param name="X">Horizontal position.</param>
/// <param name="Y">Vertical position.</param>
/// <param name="VelocityX">Horizontal travel per tick.</param>
/// <param name="VelocityY">Vertical travel per tick.</param>
public readonly record struct ProjectileView(
    ContentId<SpellDefinition> Spell,
    int X,
    int Y,
    int VelocityX,
    int VelocityY);

/// <summary>The spell an entity is preparing and its projectiles.</summary>
public sealed class CastingView : IEquatable<CastingView>
{
    /// <summary>Creates a view.</summary>
    public CastingView(
        ContentId<SpellDefinition> spell, long startTick, long finishTick, ImmutableArray<ProjectileView> projectiles)
    {
        Spell = spell;
        StartTick = startTick;
        FinishTick = finishTick;
        Projectiles = projectiles.IsDefault ? [] : projectiles;
    }

    /// <summary>Nothing being cast and nothing in flight.</summary>
    public static CastingView Empty { get; } = new(default, 0, 0, []);

    /// <summary>The spell being prepared, or empty.</summary>
    public ContentId<SpellDefinition> Spell { get; }

    /// <summary>The tick the preparation started.</summary>
    public long StartTick { get; }

    /// <summary>The tick the spell goes off.</summary>
    public long FinishTick { get; }

    /// <summary>The projectiles in flight.</summary>
    public ImmutableArray<ProjectileView> Projectiles { get; }

    /// <summary>Whether a spell is being prepared.</summary>
    public bool IsCasting => !Spell.IsEmpty;

    /// <inheritdoc />
    public bool Equals(CastingView? other) =>
        other is not null && Spell == other.Spell && StartTick == other.StartTick && FinishTick == other.FinishTick
        && Projectiles.AsSpan().SequenceEqual(other.Projectiles.AsSpan());

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as CastingView);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Spell, StartTick, FinishTick, Projectiles.Length);
}
