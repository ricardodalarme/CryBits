using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>Covers the content rules for persistent ground areas and the spells that leave them.</summary>
public sealed class AreaValidationTests
{
    private static readonly ContentId<AreaDefinition> AreaId = new(Guid.Parse("b2200000-0000-4000-8000-000000000001"));

    private static readonly ContentId<SpellDefinition> SpellId = new(
        Guid.Parse("b2200001-0000-4000-8000-000000000001")
    );

    /// <summary>A well-formed area and the spell that leaves it pass validation.</summary>
    [Fact]
    public void A_valid_area_and_area_spell_pass()
    {
        var area = Area(static area => area with { Shape = AreaShape.Line, LengthTiles = 3, WidthTiles = 1 });
        var spell = Spell(static spell => spell with { Area = AreaId });

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [area], spells: [spell]));

        Assert.True(
            report.IsValid,
            string.Join("; ", report.Diagnostics.Select(static diagnostic => diagnostic.Message))
        );
    }

    /// <summary>Out-of-range sizes, timing and growth are reported against the area source.</summary>
    [Fact]
    public void Out_of_range_area_fields_are_reported()
    {
        var area = Area(static area =>
            area with
            {
                RadiusTiles = 0,
                LengthTiles = AreaDefinition.MaxTiles + 1,
                WidthTiles = 0,
                HeightTiles = AreaDefinition.MaxTiles + 1,
                WarningTicks = -1,
                PulseIntervalTicks = AreaDefinition.MaxTicks + 1,
                Pulses = AreaDefinition.MaxPulses + 1,
                GrowPerPulseTiles = AreaDefinition.MaxTiles + 1,
                MovePerPulseTiles = -1,
                FollowCaster = true,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [area]));
        var source = FormattableString.Invariant($"area/{AreaId.Value:D}");

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidLimit
            && diagnostic.Message.Contains("sizes", StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidLimit
            && diagnostic.Message.Contains("timing", StringComparison.Ordinal)
        );
    }

    /// <summary>An unknown shape or target side is reported as an undefined enum value.</summary>
    [Fact]
    public void Unknown_area_enums_are_reported()
    {
        var area = Area(static area =>
            area with
            {
                Shape = (AreaShape)99,
                Targets = (AreaTargets)99,
                RadiusTiles = 1,
                LengthTiles = 1,
                WidthTiles = 1,
                HeightTiles = 1,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [area]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UndefinedEnum,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"area/{AreaId.Value:D}")
        );
    }

    /// <summary>An area pulse interval of zero is allowed only for a single pulse.</summary>
    [Fact]
    public void Multiple_pulses_need_an_interval()
    {
        var area = Area(static area =>
            area with
            {
                RadiusTiles = 1,
                LengthTiles = 1,
                WidthTiles = 1,
                HeightTiles = 1,
                Pulses = 2,
                PulseIntervalTicks = 0,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [area]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidLimit,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"area/{AreaId.Value:D}")
        );
    }

    /// <summary>An area cannot both follow its caster and walk on its own.</summary>
    [Fact]
    public void Following_and_moving_conflict()
    {
        var area = Area(static area =>
            area with
            {
                RadiusTiles = 1,
                LengthTiles = 1,
                WidthTiles = 1,
                HeightTiles = 1,
                FollowCaster = true,
                MovePerPulseTiles = 1,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [area]));

        var diagnostic = ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidLimit,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"area/{AreaId.Value:D}")
        );
        Assert.Contains("follow", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Area effects must stay on the target the area picked, and follow effect rules.</summary>
    [Fact]
    public void Area_effects_must_target_the_area_target()
    {
        var area = Area(static area =>
            area with
            {
                RadiusTiles = 1,
                LengthTiles = 1,
                WidthTiles = 1,
                HeightTiles = 1,
                StayEffects = [new DamageEffect(0) { Target = EffectTarget.Self }],
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [area]));
        var source = FormattableString.Invariant($"area/{AreaId.Value:D}");

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidEffect
            && diagnostic.Message.Contains("stayEffects[0].target", StringComparison.Ordinal)
        );
        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Source == source
            && diagnostic.Code == ValidationCodes.InvalidEffect
            && diagnostic.Message.Contains("stayEffects[0].amount", StringComparison.Ordinal)
        );
    }

    /// <summary>A spell that names a missing area is rejected.</summary>
    [Fact]
    public void A_spell_naming_a_missing_area_is_reported()
    {
        var spell = Spell(static spell => spell with { Area = AreaId });

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(spells: [spell]));
        var diagnostic = ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidDefinition,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"spell/{SpellId.Value:D}")
        );

        Assert.Contains(AreaId.Value.ToString("D"), diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>An area spell cannot also apply instant effects, splash a radius or fly as a projectile.</summary>
    [Fact]
    public void An_area_spell_cannot_also_be_instant_splash_or_projectile()
    {
        var area = Area(static area => area with { RadiusTiles = 1, LengthTiles = 1, WidthTiles = 1, HeightTiles = 1 });
        var spell = Spell(static spell =>
            spell with
            {
                Area = AreaId,
                RangeTiles = 5,
                Effects = [new DamageEffect(10)],
                RadiusTiles = 1,
                ProjectileSpeed = 2,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [area], spells: [spell]));
        var source = FormattableString.Invariant($"spell/{SpellId.Value:D}");
        var messages = report
            .Diagnostics.Where(diagnostic => diagnostic.Source == source)
            .Select(static diagnostic => diagnostic.Message)
            .ToArray();

        Assert.Contains(messages, message => message.Contains("effects", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("radiusTiles", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("projectile", StringComparison.Ordinal));
    }

    /// <summary>A well-formed trap passes validation.</summary>
    [Fact]
    public void A_valid_trap_passes()
    {
        var trap = Area(static area =>
            area with
            {
                IsTrap = true,
                RadiusTiles = 1,
                WarningTicks = 0,
                Pulses = 1,
                PulseIntervalTicks = 10,
                Targets = AreaTargets.Enemies,
                MaxPerOwner = 2,
                DetectionStatusKey = string.Empty,
                PerceptionStatKey = "will",
                PerceptionDifficulty = 10,
                DetectionRadiusTiles = 6,
                EnterEffects = [new DamageEffect(10)],
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [trap]));

        Assert.True(
            report.IsValid,
            string.Join("; ", report.Diagnostics.Select(static diagnostic => diagnostic.Message))
        );
    }

    /// <summary>Trap-only constraints explain what a trap must keep.</summary>
    [Fact]
    public void Trap_constraints_are_reported_with_reasons()
    {
        var trap = Area(static area =>
            area with
            {
                IsTrap = true,
                Shape = AreaShape.Circle,
                RadiusTiles = 1,
                WarningTicks = 0,
                Pulses = 1,
                PulseIntervalTicks = 10,
                Targets = AreaTargets.Everyone,
                MaxPerOwner = 0,
                GrowPerPulseTiles = 1,
                FollowCaster = true,
                StayEffects = [new DamageEffect(1)],
                LeaveEffects = [new DamageEffect(1)],
                DetectionRadiusTiles = 0,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [trap]));
        var messages = report.Diagnostics.Select(static diagnostic => diagnostic.Message).ToArray();

        Assert.Contains(messages, message => message.Contains("targets must stay Enemies", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("per owner", StringComparison.Ordinal));
        Assert.Contains(messages, message =>
            message.Contains("stayEffects and leaveEffects", StringComparison.Ordinal)
        );
        Assert.Contains(messages, message =>
            message.Contains("must stay where it is placed", StringComparison.Ordinal)
        );
        Assert.Contains(messages, message => message.Contains("no enterEffects", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("detectionRadiusTiles", StringComparison.Ordinal));
    }

    /// <summary>A trap must name existing detection references and some way to be noticed.</summary>
    [Fact]
    public void Trap_detection_must_be_reachable_and_exist()
    {
        var trap = Area(static area =>
            area with
            {
                IsTrap = true,
                RadiusTiles = 1,
                WarningTicks = 0,
                Pulses = 1,
                PulseIntervalTicks = 10,
                Targets = AreaTargets.Enemies,
                MaxPerOwner = 2,
                DetectionStatusKey = "missing_status",
                PerceptionStatKey = "missing_stat",
                PerceptionDifficulty = 10,
                DetectionRadiusTiles = 6,
                EnterEffects = [new DamageEffect(10)],
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [trap]));
        var messages = report.Diagnostics.Select(static diagnostic => diagnostic.Message).ToArray();
        Assert.Contains(messages, message => message.Contains("missing_status", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("missing_stat", StringComparison.Ordinal));

        var unreachable = Area(static area =>
            area with
            {
                IsTrap = true,
                RadiusTiles = 1,
                WarningTicks = 0,
                Pulses = 1,
                PulseIntervalTicks = 10,
                Targets = AreaTargets.Enemies,
                MaxPerOwner = 2,
                DetectionStatusKey = string.Empty,
                PerceptionStatKey = string.Empty,
                PerceptionDifficulty = 0,
                DetectionRadiusTiles = 6,
                EnterEffects = [new DamageEffect(10)],
            }
        );
        var unreachableReport = ContentValidator.Validate(ValidationTestData.CreateSnapshot(areas: [unreachable]));
        Assert.Contains(unreachableReport.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("no way to be detected", StringComparison.Ordinal)
        );
    }

    private static AreaDefinition Area(Func<AreaDefinition, AreaDefinition> change) =>
        change(
            new AreaDefinition
            {
                Id = AreaId,
                Name = ValidationTestData.ClassNameKey,
                Description = ValidationTestData.ClassDescriptionKey,
            }
        );

    private static SpellDefinition Spell(Func<SpellDefinition, SpellDefinition> change) =>
        change(
            new SpellDefinition
            {
                Id = SpellId,
                Name = ValidationTestData.ClassNameKey,
                Key = "test_area",
                Target = SpellTarget.Self,
                RangeTiles = 0,
            }
        );
}
