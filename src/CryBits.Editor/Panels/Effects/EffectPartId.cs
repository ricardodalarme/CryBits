using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Effects;

/// <summary>What a part of a visual effect is.</summary>
public enum EffectPartKind
{
    /// <summary>An animated picture, one row of the pictures.</summary>
    Picture,

    /// <summary>A group of particles, one row of the particles.</summary>
    Particles,

    /// <summary>The sound.</summary>
    Sound,

    /// <summary>Hit stop, push and the character flash.</summary>
    Hit,

    /// <summary>The light.</summary>
    Light,

    /// <summary>Screen shake and flash.</summary>
    Screen,
}

/// <summary>One part of a visual effect. The record has no parts of its own: they are read from its fields.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Row">The picture or particle group, counted from 0; 0 for the others.</param>
public readonly record struct EffectPartId(EffectPartKind Kind, int Row = 0)
{
    /// <summary>Whether it is a row of a list, which can be reordered.</summary>
    public bool IsRow => Kind is EffectPartKind.Picture or EffectPartKind.Particles;

    /// <summary>What the maker reads, the same as on the time line.</summary>
    public string Title =>
        Kind switch
        {
            EffectPartKind.Picture or EffectPartKind.Particles => FormattableString.Invariant($"{Kind} {Row + 1}"),
            EffectPartKind.Hit => "Hit",
            _ => Kind.ToString(),
        };

    /// <summary>The parts an effect has, in the order they are listed.</summary>
    internal static List<EffectPartId> Of(VisualEffectDefinition effect)
    {
        var parts = new List<EffectPartId>();
        parts.AddRange(
            Enumerable.Range(0, effect.Pictures.Length).Select(static row => new EffectPartId(default, row))
        );
        parts.AddRange(
            Enumerable
                .Range(0, effect.Particles.Length)
                .Select(static row => new EffectPartId(EffectPartKind.Particles, row))
        );
        if (effect.Sound is not null)
        {
            parts.Add(new(EffectPartKind.Sound));
        }

        if (effect.HitStopMs > 0 || effect.PushPixels > 0 || effect.VictimFlashMs > 0)
        {
            parts.Add(new(EffectPartKind.Hit));
        }

        if (effect.LightRadius > 0)
        {
            parts.Add(new(EffectPartKind.Light));
        }

        if (effect.ShakePixels > 0 || effect.FlashOpacity > 0)
        {
            parts.Add(new(EffectPartKind.Screen));
        }

        return parts;
    }
}
