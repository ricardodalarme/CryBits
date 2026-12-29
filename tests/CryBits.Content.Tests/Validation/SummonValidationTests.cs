using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Validation;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>Covers the content rules for summons and the effects that call them.</summary>
public sealed class SummonValidationTests
{
    private static readonly ContentId<SummonDefinition> SummonId = new(
        Guid.Parse("b2300000-0000-4000-8000-000000000001")
    );

    private static readonly ContentId<SpellDefinition> SpellId = new(
        Guid.Parse("b2300001-0000-4000-8000-000000000001")
    );

    /// <summary>A well-formed summon and the spell that calls it pass validation.</summary>
    [Fact]
    public void A_valid_summon_and_summon_spell_pass()
    {
        var summon = Summon(static summon => summon);
        var spell = Spell(static spell => spell with { Effects = [new SummonEffect(SummonId)] });

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(summons: [summon], spells: [spell]));

        Assert.True(report.IsValid, string.Join("; ", report.Diagnostics.Select(static d => d.Message)));
    }

    /// <summary>Out-of-range limits and an unknown order are reported against the summon source.</summary>
    [Fact]
    public void Out_of_range_summon_fields_are_reported()
    {
        var summon = Summon(static summon =>
            summon with
            {
                DurationTicks = 0,
                MaxPerOwner = SummonDefinition.MaxPerOwnerLimit + 1,
                Order = (SummonOrder)99,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(summons: [summon]));
        var source = FormattableString.Invariant($"summon/{SummonId.Value:D}");

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidLimit
            && diagnostic.Message.Contains("durationTicks", StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidLimit
            && diagnostic.Message.Contains("maxPerOwner", StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source && diagnostic.Code == ValidationCodes.UndefinedEnum
        );
    }

    /// <summary>A summon needs an attackable NPC template that exists.</summary>
    [Fact]
    public void A_summon_needs_an_existing_attackable_npc()
    {
        var unattackable = ValidationTestData.CreateNpc() with { Unattackable = true };
        var summon = Summon(static summon => summon);
        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(npcs: [unattackable], summons: [summon])
        );
        var source = FormattableString.Invariant($"summon/{SummonId.Value:D}");

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidDefinition
            && diagnostic.Message.Contains("unattackable", StringComparison.Ordinal)
        );

        var missing = Summon(static summon => summon with { Npc = ValidationTestData.UnknownNpcId });
        var missingReport = ContentValidator.Validate(ValidationTestData.CreateSnapshot(summons: [missing]));
        Assert.Contains(missingReport.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.MissingNpc
            && diagnostic.Message.Contains("npc", StringComparison.Ordinal)
        );
    }

    /// <summary>A summon effect naming a missing summon is reported on the effect field.</summary>
    [Fact]
    public void A_summon_effect_naming_a_missing_summon_is_reported()
    {
        var spell = Spell(static spell => spell with { Effects = [new SummonEffect(SummonId)] });

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(spells: [spell]));
        var source = FormattableString.Invariant($"spell/{SpellId.Value:D}");

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidEffect
            && diagnostic.Message.Contains("does not exist", StringComparison.Ordinal)
        );
    }

    /// <summary>Summon effects are only allowed on spells, where the limit is checked before cost.</summary>
    [Fact]
    public void Summon_effects_are_rejected_outside_spells()
    {
        var summon = Summon(static summon => summon);
        var item = ValidationTestData.CreateItem() with { Effects = [new SummonEffect(SummonId)] };
        var status = new StatusDefinition
        {
            Id = new ContentId<StatusDefinition>(Guid.Parse("b2300000-0000-4000-8000-000000000011")),
            Name = ValidationTestData.ClassNameKey,
            Key = "summon_test",
            OnStartEffects = [new SummonEffect(SummonId)],
        };
        var area = new AreaDefinition
        {
            Id = new ContentId<AreaDefinition>(Guid.Parse("b2300000-0000-4000-8000-000000000012")),
            Name = ValidationTestData.ClassNameKey,
            Description = ValidationTestData.ClassDescriptionKey,
            EnterEffects = [new SummonEffect(SummonId)],
        };
        var dialogue = new DialogueDefinition
        {
            Id = new ContentId<DialogueDefinition>(Guid.Parse("b2300000-0000-4000-8000-000000000013")),
            Name = ValidationTestData.ClassNameKey,
            Nodes =
            [
                new DialogueNode
                {
                    Key = "start",
                    Text = ValidationTestData.ClassNameKey,
                    Choices =
                    [
                        new DialogueChoice
                        {
                            Text = ValidationTestData.ClassNameKey,
                            Effects = [new SummonEffect(SummonId)],
                        },
                    ],
                },
            ],
        };

        var snapshot = ValidationTestData.CreateSnapshot(
            items: [item],
            statuses: [status],
            areas: [area],
            dialogues: [dialogue],
            summons: [summon]
        );
        var report = ContentValidator.Validate(snapshot);

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source?.StartsWith("item/", StringComparison.Ordinal) == true
            && diagnostic.Message.Contains("only allowed on a spell", StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source?.StartsWith("status/", StringComparison.Ordinal) == true
            && diagnostic.Message.Contains("only allowed on a spell", StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source?.StartsWith("area/", StringComparison.Ordinal) == true
            && diagnostic.Message.Contains("only allowed on a spell", StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source?.StartsWith("dialogue/", StringComparison.Ordinal) == true
            && diagnostic.Message.Contains("only allowed on a spell", StringComparison.Ordinal)
        );
    }

    private static SummonDefinition Summon(Func<SummonDefinition, SummonDefinition> change) =>
        change(
            new SummonDefinition
            {
                Id = SummonId,
                Name = ValidationTestData.ClassNameKey,
                Description = ValidationTestData.ClassDescriptionKey,
                Npc = ValidationTestData.NpcId,
                DurationTicks = 600,
                MaxPerOwner = 1,
                Order = SummonOrder.Follow,
                AttacksOwnerTarget = true,
            }
        );

    private static SpellDefinition Spell(Func<SpellDefinition, SpellDefinition> change) =>
        change(
            new SpellDefinition
            {
                Id = SpellId,
                Name = ValidationTestData.ClassNameKey,
                Key = "test_summon",
                Target = SpellTarget.Self,
                RangeTiles = 0,
            }
        );
}
