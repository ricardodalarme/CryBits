using CryBits.Content.Definitions;

namespace Mining.Shared;

/// <summary>Pushes a target a number of tiles in the direction it faces.</summary>
/// <param name="Tiles">The number of tiles to push; must be positive.</param>
public sealed record KnockbackEffect(int Tiles) : Effect
{
    /// <inheritdoc />
    public override string Type => MiningEffects.KnockbackType;
}

/// <summary>The sample module's custom effect kinds. <see cref="MiningShared"/> registers them.</summary>
public static class MiningEffects
{
    /// <summary>The JSON discriminator of <see cref="KnockbackEffect"/>.</summary>
    public const string KnockbackType = "mygame.knockback";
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
