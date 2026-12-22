using CryBits.Content.Definitions;

namespace Mining.Shared;

/// <summary>Pushes a target a number of tiles in the direction it faces.</summary>
/// <param name="Tiles">The number of tiles to push; must be positive.</param>
public sealed record KnockbackEffect(int Tiles) : Effect
{
    /// <inheritdoc />
    public override string Type => MiningEffects.KnockbackType;
}

/// <summary>Registers the sample module's custom effect kinds.</summary>
public static class MiningEffects
{
    /// <summary>The JSON discriminator of <see cref="KnockbackEffect"/>.</summary>
    public const string KnockbackType = "mygame.knockback";

    /// <summary>Returns a registry that also knows the module's effect kinds and codecs.</summary>
    /// <param name="registry">The base registry to extend.</param>
    /// <returns>A new registry; the supplied one is unchanged.</returns>
    public static EffectRegistry Register(EffectRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry.Register<KnockbackEffect>(KnockbackType, new KnockbackCodec());
    }
}

/// <summary>Serializes <see cref="KnockbackEffect"/> for authoring, bundles, and the editor.</summary>
public sealed class KnockbackCodec : IEffectCodec<KnockbackEffect>
{
    /// <inheritdoc />
    public EffectFields WriteFields(KnockbackEffect effect) =>
        new EffectFieldsBuilder().AddInt("tiles", effect.Tiles).Build();

    /// <inheritdoc />
    public KnockbackEffect ReadFields(EffectFields fields) => new(fields.GetInt("tiles"));
}
