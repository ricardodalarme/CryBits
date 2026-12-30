using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Tests.Validation;

/// <summary>Covers validation of the shared item effects and their field paths.</summary>
public sealed class EffectValidationTests
{
    /// <summary>All nine built-in effect kinds validate when their fields and references resolve.</summary>
    [Fact]
    public void Valid_built_in_effects_pass_validation()
    {
        var item = ValidationTestData.CreateItem() with
        {
            Effects =
            [
                new DamageEffect(10),
                new HealEffect(5),
                new ChangeVitalEffect(VitalKind.Hp, -5),
                new GiveItemEffect(ValidationTestData.ItemId, 1),
                new TakeItemEffect(ValidationTestData.ItemId, 1),
                new GiveExperienceEffect(10),
                new WarpEffect(ValidationTestData.FirstMapId, new Core.Math.TilePosition(1, 1)),
                new SetRespawnEffect(ValidationTestData.FirstMapId, new Core.Math.TilePosition(2, 2)),
                new ApplyStatusEffect("burning", 5),
                new RemoveStatusEffect("burning"),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        Assert.True(
            report.IsValid,
            string.Join("; ", report.Diagnostics.Select(static diagnostic => diagnostic.Message))
        );
    }

    /// <summary>A warp to a tile nobody can stand on is reported.</summary>
    [Fact]
    public void A_warp_to_a_blocked_tile_is_reported()
    {
        var item = ValidationTestData.CreateItem() with
        {
            Effects = [new WarpEffect(ValidationTestData.FirstMapId, ValidationTestData.FirstMapBlockedTile)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.BlockedTile,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    /// <summary>Each malformed effect field is reported once with the item source and the field path.</summary>
    [Fact]
    public void Invalid_effect_fields_name_the_item_and_effect_path()
    {
        var item = ValidationTestData.CreateItem() with
        {
            Effects =
            [
                new DamageEffect(0),
                new HealEffect(-1),
                new ChangeVitalEffect((VitalKind)99, 0),
                new GiveItemEffect(ValidationTestData.UnknownItemId, 0),
                new TakeItemEffect(ValidationTestData.UnknownItemId, 1),
                new GiveExperienceEffect(0),
                new WarpEffect(ValidationTestData.UnknownMapId, default),
                new ApplyStatusEffect(" ", 0),
                new RemoveStatusEffect(""),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));
        var source = FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}");
        var messages = report.Diagnostics.Select(static diagnostic => diagnostic.Message).ToArray();

        Assert.Contains(messages, message => message.Contains("effects[0].amount", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[1].amount", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[2].vital", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[2].amount", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[3].item", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[3].amount", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[4].item", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[5].amount", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[6].map", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[7].status", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[7].durationTicks", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("effects[8].status", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message =>
            message.Contains(Guid.Empty.ToString("D"), StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.UndefinedEnum && diagnostic.Source == source
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.MissingItem && diagnostic.Source == source
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.MissingMap && diagnostic.Source == source
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidEffect && diagnostic.Severity == DiagnosticSeverity.Error
        );
    }

    /// <summary>A warp target outside the map bounds is reported with its position field.</summary>
    [Fact]
    public void Warp_outside_map_bounds_is_reported()
    {
        var item = ValidationTestData.CreateItem() with
        {
            Effects = [new WarpEffect(ValidationTestData.FirstMapId, new Core.Math.TilePosition(100, 100))],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));
        var diagnostic = ValidationAssertions.AssertContains(report, ValidationCodes.OutOfBounds);

        Assert.Contains("effects[0].position", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A respawn shrine effect pointing outside the map bounds is reported with its position field.</summary>
    [Fact]
    public void Set_respawn_outside_map_bounds_is_reported()
    {
        var item = ValidationTestData.CreateItem() with
        {
            Effects = [new SetRespawnEffect(ValidationTestData.FirstMapId, new Core.Math.TilePosition(100, 100))],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));
        var diagnostic = ValidationAssertions.AssertContains(report, ValidationCodes.OutOfBounds);

        Assert.Contains("effects[0].position", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A registered custom effect kind validates when the caller supplies its registry.</summary>
    [Fact]
    public void Registered_custom_effect_passes_validation()
    {
        var registry = ContentVocabulary.BuiltIn.Register<CustomEffect>("mygame.custom");
        var item = ValidationTestData.CreateItem() with { Effects = [new CustomEffect(2)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]), registry);

        Assert.True(
            report.IsValid,
            string.Join("; ", report.Diagnostics.Select(static diagnostic => diagnostic.Message))
        );
    }

    /// <summary>More authored effects than one item may hold are rejected instead of partially applied.</summary>
    [Fact]
    public void Item_with_too_many_effects_is_rejected()
    {
        var effects = Enumerable
            .Range(0, EffectLimits.MaxEffectsPerItem + 1)
            .Select(_ => (Effect)new HealEffect(1))
            .ToImmutableArray();
        var item = ValidationTestData.CreateItem() with { Effects = effects };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));
        var diagnostic = ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidEffect,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );

        Assert.Contains("65", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("64", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>An effect type the built-in registry does not know is rejected, not ignored.</summary>
    [Fact]
    public void Unknown_effect_type_is_reported()
    {
        var item = ValidationTestData.CreateItem() with { Effects = [new UnknownEffect()] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));
        var diagnostic = ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UnknownEffect,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );

        Assert.Contains("effects[0]", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("mygame.unknown", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A respawn place on a private or party-copy map is rejected at validation time.</summary>
    [Fact]
    public void Set_respawn_effect_on_copied_map_is_rejected()
    {
        var baseSnapshot = ValidationTestData.CreateSnapshot();
        var map = baseSnapshot.Maps.Items[0];
        var copiedMap = new Content.Maps.MapContent(
            map.Definition with
            {
                Copy = new Content.Maps.Areas.MapCopyRule { Kind = Content.Maps.Areas.MapCopies.Party },
            },
            map.Chunks
        );
        var item = ValidationTestData.CreateItem() with
        {
            Effects = [new SetRespawnEffect(copiedMap.Definition.Id, new Core.Math.TilePosition(1, 1))],
        };
        var snapshot = ValidationTestData.CreateSnapshot(items: [item], maps: [copiedMap]);

        var report = ContentValidator.Validate(snapshot);

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidEffect,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    private sealed record CustomEffect(int Power) : Effect
    {
        public override string Type => "mygame.custom";
    }

    private sealed record UnknownEffect : Effect
    {
        public override string Type => "mygame.unknown";
    }
}
