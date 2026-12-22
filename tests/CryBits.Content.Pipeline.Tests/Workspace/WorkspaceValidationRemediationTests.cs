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
    /// <summary>Validation reports a stable revision-required diagnostic instead of throwing.</summary>
    [Fact]
    public void Missing_revision_returns_a_diagnostic()
    {
        var key = new LocalizationKey("item.workspace.name");
        var workspace = ContentWorkspace.Open(ContentSnapshot.Empty);
        workspace.Apply(new SetLocalizationEdit("en", key, "First"));

        var result = workspace.Validate(TestContext.Current.CancellationToken);

        Assert.True(result.RevisionRequired);
        Assert.True(result.HasErrors);
        Assert.False(result.IsValid);
        Assert.Null(result.Report);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == WorkspaceValidationCodes.RevisionRequired);
    }

    /// <summary>Validation under an explicit draft revision runs normally.</summary>
    [Fact]
    public void Validation_under_a_revision_runs_normally()
    {
        var key = new LocalizationKey("item.workspace.name");
        var workspace = ContentWorkspace.Open(ContentSnapshot.Empty);
        workspace.Apply(new SetLocalizationEdit("en", key, "First"));

        var result = workspace.Validate(
            WorkspaceTestData.CandidateRevision,
            TestContext.Current.CancellationToken);

        Assert.False(result.RevisionRequired);
        Assert.True(result.IsValid);
        Assert.NotNull(result.Report);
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
        ContentWorkspace workspace,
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
