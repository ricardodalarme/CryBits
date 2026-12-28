using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the localization diagnostic codes.</summary>
public sealed class LocalizationValidationTests
{
    /// <summary>A definition name key missing from the fallback locale is rejected.</summary>
    [Fact]
    public void Missing_localization_key_is_reported()
    {
        var entries = ValidationTestData.CreateEntries().Remove(ValidationTestData.ItemNameKey);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(localization: ValidationTestData.CreateLocalization(entries))
        );

        var diagnostic = ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingKey,
            DiagnosticSeverity.Error,
            ValidationTestData.ItemNameKey.Value
        );

        Assert.Contains("item.potion.name", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A missing map name key is rejected.</summary>
    [Fact]
    public void Missing_map_name_key_is_reported()
    {
        var entries = ValidationTestData.CreateEntries().Remove(ValidationTestData.SecondMapNameKey);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(localization: ValidationTestData.CreateLocalization(entries))
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingKey,
            DiagnosticSeverity.Error,
            ValidationTestData.SecondMapNameKey.Value
        );
    }

    /// <summary>A class look's name and description keys must exist too.</summary>
    [Fact]
    public void Missing_look_keys_are_reported()
    {
        var look = new LookDefinition
        {
            Id = new ContentId<LookDefinition>(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001")),
            Name = new LocalizationKey("look.missing.name"),
            Description = new LocalizationKey("look.missing.description"),
            Layers = [new LookLayer { Role = LookLayerRole.Body, Sheet = ValidationTestData.SpriteAssetId }],
        };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(classes: [ValidationTestData.CreateClass() with { Looks = [look] }])
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingKey,
            DiagnosticSeverity.Error,
            "look.missing.name"
        );
        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingKey,
            DiagnosticSeverity.Error,
            "look.missing.description"
        );
    }

    /// <summary>An empty translation is a warning, not a blocking error.</summary>
    [Fact]
    public void Empty_translation_is_a_warning()
    {
        var entries = ValidationTestData.CreateEntries().SetItem(ValidationTestData.ItemNameKey, string.Empty);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(localization: ValidationTestData.CreateLocalization(entries))
        );

        var diagnostic = ValidationAssertions.AssertContains(
            report,
            ValidationCodes.EmptyTranslation,
            DiagnosticSeverity.Warning,
            ValidationTestData.ItemNameKey.Value
        );

        Assert.Contains("en", diagnostic.Message, StringComparison.Ordinal);
        Assert.True(report.IsValid);
        Assert.Equal(0, report.ErrorCount);
    }

    /// <summary>A whitespace translation is a warning.</summary>
    [Fact]
    public void Whitespace_translation_is_a_warning()
    {
        var entries = ValidationTestData.CreateEntries().SetItem(ValidationTestData.NpcNameKey, "   ");

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(localization: ValidationTestData.CreateLocalization(entries))
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.EmptyTranslation,
            DiagnosticSeverity.Warning,
            ValidationTestData.NpcNameKey.Value
        );
    }

    /// <summary>A null translation value is a warning and never throws.</summary>
    [Fact]
    public void Null_translation_is_a_warning()
    {
        var entries = ValidationTestData.CreateEntries().SetItem(ValidationTestData.NpcNameKey, null!);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(localization: ValidationTestData.CreateLocalization(entries))
        );

        ValidationAssertions.AssertContains(report, ValidationCodes.EmptyTranslation, DiagnosticSeverity.Warning);
    }

    /// <summary>An empty localization set reports every referenced key as missing.</summary>
    [Fact]
    public void Empty_localization_set_reports_every_referenced_key()
    {
        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(localization: LocalizationSet.Empty));

        Assert.Equal(ValidationTestData.CreateEntries().Count, report.ErrorCount);
        ValidationAssertions.AssertCanonicalOrder(report.Diagnostics);

        foreach (var diagnostic in report.Diagnostics)
        {
            Assert.Equal(ValidationCodes.MissingKey, diagnostic.Code);
        }
    }
}
