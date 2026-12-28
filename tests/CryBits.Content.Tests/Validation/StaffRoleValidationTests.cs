using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the staff role definition rules.</summary>
public sealed class StaffRoleValidationTests
{
    [Fact]
    public void A_valid_staff_role_with_map_scope_passes()
    {
        var role = Role() with { AllowedMaps = [ValidationTestData.FirstMapId] };

        var report = ContentValidator.Validate(WithRoles(role));

        Assert.True(report.IsValid, string.Join(Environment.NewLine, report.Diagnostics.Select(static d => d.Message)));
    }

    [Fact]
    public void A_mark_longer_than_the_limit_is_reported()
    {
        var role = Role() with { Mark = new string('x', StaffRoleDefinition.MaxMarkLength + 1) };

        var report = ContentValidator.Validate(WithRoles(role));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidDefinition, DiagnosticSeverity.Error);
    }

    [Fact]
    public void A_map_that_does_not_exist_is_reported()
    {
        var role = Role() with { AllowedMaps = [ValidationTestData.UnknownMapId] };

        var report = ContentValidator.Validate(WithRoles(role));

        ValidationAssertions.AssertContains(report, ValidationCodes.MissingMap, DiagnosticSeverity.Error);
    }

    [Fact]
    public void An_unknown_right_value_is_reported()
    {
        var role = Role() with { Rights = (StaffRight)9999 };

        var report = ContentValidator.Validate(WithRoles(role));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidDefinition, DiagnosticSeverity.Error);
    }

    private static StaffRoleDefinition Role() =>
        new()
        {
            Id = new(Guid.Parse("e31002a0-0000-4000-8000-000000000001")),
            Name = ValidationTestData.FirstMapNameKey,
            Mark = "[Helper]",
            Rights = StaffRight.Mute | StaffRight.ReadReports,
        };

    private static ContentSnapshot WithRoles(params StaffRoleDefinition[] roles)
    {
        var basic = ValidationTestData.CreateSnapshot();
        return new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions with
            {
                StaffRoles = new DefinitionCatalog<StaffRoleDefinition>(roles),
            },
            basic.Maps,
            basic.Assets,
            basic.Rules,
            basic.Localization
        );
    }
}
