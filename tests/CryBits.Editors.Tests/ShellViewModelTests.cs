using CryBits.Content.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The shell view model: navigation, workspace state, diagnostics, and the publish commands.
/// </summary>
public sealed class ShellViewModelTests
{
    [Fact]
    public void Modules_ContainEveryRequiredEntryAndDoNotFakeDeferredWork()
    {
        var gateway = new FakeContentServiceGateway();
        using var shell = CreateShell(gateway, out _);

        Assert.Equal(8, shell.Modules.Count);
        Assert.Equal(
            ["maps", "definitions", "tilesets", "hud", "theme", "localization", "validation", "publish"],
            shell.Modules.Select(static module => module.Id));
        Assert.Equal(6, shell.Modules.Count(static module => module.IsDeferred));
        Assert.All(
            shell.Modules.Where(static module => module.IsDeferred),
            module => Assert.Contains("later package", module.PlaceholderLabel, StringComparison.OrdinalIgnoreCase));
        Assert.False(shell.Modules.Single(static module => module.Id == "validation").IsDeferred);
        Assert.False(shell.Modules.Single(static module => module.Id == "publish").IsDeferred);
    }

    [Fact]
    public async Task OpenAsync_LoadsTheBaseRevisionAndShowsTheAuditIdentity()
    {
        var gateway = new FakeContentServiceGateway();
        using var shell = CreateShell(gateway, out var factory);

        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        Assert.True(shell.IsWorkspaceOpen);
        Assert.Equal(1, factory.Opens);
        Assert.Equal("test-editor", shell.AuditIdentity);
        Assert.Contains("c0c0c0c0", shell.BaseRevisionText, StringComparison.OrdinalIgnoreCase);
        Assert.False(shell.IsDirty);
        Assert.Equal("Clean", shell.DirtySummary);
    }

    [Fact]
    public async Task ApplyUndoRedo_UpdatesDirtyDiffAndCommands()
    {
        var gateway = new FakeContentServiceGateway();
        using var shell = CreateShell(gateway, out _);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        Assert.True(shell.IsDirty);
        Assert.True(shell.UndoCommand.CanExecute(null));
        Assert.Single(shell.DiffChanges);
        Assert.Equal("1 document(s) changed", shell.DiffSummary);

        shell.UndoCommand.Execute(null);

        Assert.False(shell.IsDirty);
        Assert.False(shell.UndoCommand.CanExecute(null));
        Assert.True(shell.RedoCommand.CanExecute(null));
        Assert.Empty(shell.DiffChanges);

        shell.RedoCommand.Execute(null);

        Assert.True(shell.IsDirty);
        Assert.Single(shell.DiffChanges);

        shell.RevertCommand.Execute(null);

        Assert.False(shell.IsDirty);
        Assert.Empty(shell.DiffChanges);
    }

    [Fact]
    public async Task NavigateDiagnostic_SelectsTheOwningModuleAndDocument()
    {
        var gateway = new FakeContentServiceGateway();
        using var shell = CreateShell(gateway, out _);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        var path = DocumentPath.Localization("en", EditorTestData.Key);
        shell.SelectedDiagnostic = new DiagnosticItemViewModel(
            new CryBits.Core.Diagnostics.Diagnostic(
                "content.localization.missing",
                CryBits.Core.Diagnostics.DiagnosticSeverity.Warning,
                "Missing text.",
                "item.test.name"),
            path);

        shell.NavigateDiagnosticCommand.Execute(null);

        Assert.Equal("localization", shell.SelectedModule?.Id);
        Assert.Contains("localization/en/item.test.name", shell.NavigationTarget, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishConflict_ShowsABlockingDialogAndKeepsLiveUntouched()
    {
        var gateway = new FakeContentServiceGateway();
        using var shell = CreateShell(gateway, out var _, out var dialogs);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());
        gateway.ConflictOnPublish = true;

        await shell.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Contains(dialogs.Errors, entry => entry.Title == "Stale workspace");
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
    }

    [Fact]
    public async Task PublishFailure_ShowsABlockingDialogAndKeepsLiveUntouched()
    {
        var gateway = new FakeContentServiceGateway { FailPublish = true };
        using var shell = CreateShell(gateway, out var _, out var dialogs);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        await shell.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Contains(dialogs.Errors, entry => entry.Title == "Publish failed");
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
    }

    [Fact]
    public async Task PublishThenPromoteAndRollback_GoesThroughTheService()
    {
        var gateway = new FakeContentServiceGateway();
        using var shell = CreateShell(gateway, out var _, out var dialogs);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        await shell.PublishAsync(TestContext.Current.CancellationToken);

        Assert.NotEqual("—", shell.LastPublishedRevision);
        Assert.NotEqual("—", shell.ValidationReportIdentity);
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
        Assert.NotEmpty(shell.Revisions);

        shell.SelectedRevision = shell.Revisions[0];
        await shell.PromoteAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(dialogs.Confirmations);
        Assert.Equal(shell.Revisions[0].Revision, gateway.LiveRevision);

        shell.SelectedRevision = new EditorRevisionRecord(
            EditorTestData.BaseRevision,
            ContentRevision.Empty,
            "Live",
            "report-live",
            "test-editor",
            "2026-01-01T00:00:00Z",
            true);
        await shell.RollbackAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
    }

    [Fact]
    public async Task OpenFailure_ShowsABlockingDialog()
    {
        var gateway = new FakeContentServiceGateway { FailOpen = true };
        using var shell = CreateShell(gateway, out var _, out var dialogs);

        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        Assert.False(shell.IsWorkspaceOpen);
        Assert.Contains(dialogs.Errors, entry => entry.Title == "Cannot open workspace");
    }

    [Fact]
    public async Task Dispose_ReleasesTheOpenSession()
    {
        var gateway = new FakeContentServiceGateway();
        var shell = CreateShell(gateway, out _);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        shell.Dispose();

        Assert.False(shell.IsWorkspaceOpen);
    }

    private static ShellViewModel CreateShell(
        FakeContentServiceGateway gateway,
        out FakeEditorSessionFactory factory)
    {
        return CreateShell(gateway, out factory, out _);
    }

    private static ShellViewModel CreateShell(
        FakeContentServiceGateway gateway,
        out FakeEditorSessionFactory factory,
        out FakeEditorDialogs dialogs)
    {
        factory = new FakeEditorSessionFactory(gateway);
        dialogs = new FakeEditorDialogs();
        return new ShellViewModel(factory, dialogs, EditorTestData.Options());
    }
}
