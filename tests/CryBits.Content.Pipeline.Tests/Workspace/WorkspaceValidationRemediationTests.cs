using CryBits.Content.Pipeline.Session;
using CryBits.Content.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Validation;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies non-throwing validation and improved diagnostic navigation.</summary>
public sealed class WorkspaceValidationRemediationTests
{
    /// <summary>Content with no revision of its own is edited and checked like any other.</summary>
    [Fact]
    public void Content_without_a_revision_is_checked_normally()
    {
        var workspace = new ProjectSession(ContentSnapshot.Empty);
        workspace.Apply(new SetLocalizationEdit("en", new LocalizationKey("item.workspace.name"), "First"));

        var result = workspace.Validate(TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Equal(result.Report.ErrorCount, result.ErrorCount);
    }

    /// <summary>Map spawn, NPC, and warp sources navigate to the map metadata document.</summary>
    [Fact]
    public void Map_record_diagnostics_navigate_to_the_map()
    {
        var workspace = WorkspaceTestData.Open();
        var map = FormattableString.Invariant($"map/{WorkspaceTestData.FirstMapId.Value:D}");
        var expected = DocumentPath.Map(WorkspaceTestData.FirstMapId);

        AssertNavigation(workspace, $"{map}/spawn/1", expected);
        AssertNavigation(workspace, $"{map}/npc/8,8", expected);
        AssertNavigation(workspace, $"{map}/warp/12,12", expected);
    }

    /// <summary>A non-fallback empty translation navigates to the locale that is actually blank.</summary>
    [Fact]
    public void Non_fallback_localization_diagnostic_navigates_to_that_locale()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(new SetLocalizationEdit("pt-BR", ValidationTestData.ItemNameKey, string.Empty));

        var report = workspace.Validate(TestContext.Current.CancellationToken);
        var diagnostic = Assert.Single(
            report.Diagnostics,
            candidate => candidate.Code == ValidationCodes.EmptyTranslation &&
                candidate.Source == ValidationTestData.ItemNameKey.Value);

        Assert.True(workspace.TryResolveDiagnostic(diagnostic, out var path));
        Assert.Equal(
            DocumentPath.Localization("pt-BR", ValidationTestData.ItemNameKey),
            path);
    }

    private static void AssertNavigation(
        ProjectSession workspace,
        string source,
        DocumentPath expected)
    {
        var diagnostic = new Diagnostic(
            "content.spatial.out-of-bounds",
            DiagnosticSeverity.Error,
            "Synthetic diagnostic for navigation.",
            source);

        Assert.True(workspace.TryResolveDiagnostic(diagnostic, out var path));
        Assert.Equal(expected, path);
    }
}
