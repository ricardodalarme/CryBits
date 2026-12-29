using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Definitions;

/// <summary>
/// Covers the open effect registry: built-in names, custom registration, duplicate rejection, and
/// unknown lookups.
/// </summary>
public sealed class EffectRegistryTests
{
    /// <summary>The built-in registry carries every supported effect kind by its JSON name.</summary>
    [Fact]
    public void Built_in_registry_contains_every_effect_name()
    {
        Assert.Equal(
            [
                EffectTypes.ApplyStatus,
                EffectTypes.ChangeClass,
                EffectTypes.ChangeVital,
                EffectTypes.Damage,
                EffectTypes.Dash,
                EffectTypes.Drain,
                EffectTypes.FullRestore,
                EffectTypes.GiveExperience,
                EffectTypes.GiveItem,
                EffectTypes.GiveStatPoints,
                EffectTypes.Heal,
                EffectTypes.LearnRecipe,
                EffectTypes.LearnSpell,
                EffectTypes.PlayVisual,
                EffectTypes.RemoveStatus,
                EffectTypes.ResetStats,
                EffectTypes.Revive,
                EffectTypes.SetRespawn,
                EffectTypes.SetVariable,
                EffectTypes.Summon,
                EffectTypes.TakeItem,
                EffectTypes.Warp,
            ],
            ContentVocabulary.BuiltIn.Names
        );
        Assert.Equal(22, ContentVocabulary.BuiltIn.Count);

        Assert.True(ContentVocabulary.BuiltIn.TryGetType(EffectTypes.Damage, out var damageType));
        Assert.Equal(typeof(DamageEffect), damageType);
        Assert.True(ContentVocabulary.BuiltIn.TryGetName(typeof(HealEffect), out var healName));
        Assert.Equal(EffectTypes.Heal, healName);
    }

    /// <summary>Every built-in record reports the discriminator the registry maps back to its type.</summary>
    [Fact]
    public void Every_built_in_effect_type_round_trips_through_the_registry()
    {
        Effect[] effects =
        [
            new DamageEffect(1),
            new HealEffect(1),
            new ChangeVitalEffect(VitalKind.Hp, 1),
            new GiveItemEffect(ContentId<ItemDefinition>.Empty, 1),
            new TakeItemEffect(ContentId<ItemDefinition>.Empty, 1),
            new GiveExperienceEffect(1),
            new WarpEffect(default, default),
            new SetRespawnEffect(default, default),
            new LearnRecipeEffect(default),
            new ApplyStatusEffect("status", 1),
            new RemoveStatusEffect("status"),
            new SummonEffect(ContentId<SummonDefinition>.Empty),
        ];

        foreach (var effect in effects)
        {
            Assert.True(ContentVocabulary.BuiltIn.TryGetName(effect.GetType(), out var name));
            Assert.Equal(effect.Type, name);
            Assert.True(ContentVocabulary.BuiltIn.TryGetType(effect.Type, out var type));
            Assert.Equal(effect.GetType(), type);
        }
    }

    /// <summary>A module registration returns a new registry and leaves the original unchanged.</summary>
    [Fact]
    public void Custom_registration_extends_a_copy_and_resolves_both_ways()
    {
        var extended = ContentVocabulary.BuiltIn.Register<TestEffect>("mygame.test");

        Assert.False(ContentVocabulary.BuiltIn.Contains("mygame.test"));
        Assert.True(extended.Contains("mygame.test"));
        Assert.Equal(ContentVocabulary.BuiltIn.Count + 1, extended.Count);
        Assert.True(extended.TryGetType("mygame.test", out var type));
        Assert.Equal(typeof(TestEffect), type);
        Assert.True(extended.TryGetName(typeof(TestEffect), out var name));
        Assert.Equal("mygame.test", name);
        Assert.Contains("mygame.test", extended.Names);
        Assert.Contains(EffectTypes.Damage, extended.Names);
    }

    /// <summary>An unknown name or type is rejected without throwing.</summary>
    [Fact]
    public void Unknown_effect_name_and_type_are_not_resolved()
    {
        Assert.False(ContentVocabulary.BuiltIn.Contains("mygame.unknown"));
        Assert.False(ContentVocabulary.BuiltIn.TryGetType("mygame.unknown", out _));
        Assert.False(ContentVocabulary.BuiltIn.TryGetName(typeof(TestEffect), out _));
    }

    /// <summary>A discriminator that does not fit FixedString64 is refused instead of truncated in events.</summary>
    [Fact]
    public void Overlong_effect_name_is_refused()
    {
        var tooLong = new string('a', FixedString64.Capacity + 1);

        var error = Assert.Throws<ArgumentException>(() => ContentVocabulary.BuiltIn.Register<TestEffect>(tooLong));
        Assert.Contains("64", error.Message, StringComparison.Ordinal);

        var fits = new string('a', FixedString64.Capacity);
        var extended = ContentVocabulary.BuiltIn.Register<TestEffect>(fits);
        Assert.True(extended.Contains(fits));
    }

    /// <summary>Duplicate names, duplicate types, invalid names, and non-effect types are refused.</summary>
    [Fact]
    public void Invalid_registrations_are_refused()
    {
        Assert.Throws<ArgumentException>(() => ContentVocabulary.BuiltIn.Register<TestEffect>(EffectTypes.Damage));
        Assert.Throws<ArgumentException>(() => ContentVocabulary.BuiltIn.Register<DamageEffect>("mygame.other"));
        Assert.Throws<ArgumentException>(() => ContentVocabulary.BuiltIn.Register<TestEffect>("MyGame Bad"));
        Assert.Throws<ArgumentException>(() => ContentVocabulary.BuiltIn.Register<TestEffect>(""));
        Assert.Throws<ArgumentException>(() =>
            ContentVocabulary.BuiltIn.Register("mygame.not-an-effect", typeof(string))
        );
        Assert.Throws<ArgumentNullException>(() => ContentVocabulary.BuiltIn.Register(null!, typeof(TestEffect)));
        Assert.Throws<ArgumentNullException>(() => ContentVocabulary.BuiltIn.Register("mygame.test", null!));
    }

    private sealed record TestEffect : Effect
    {
        public override string Type => "mygame.test";
    }
}
