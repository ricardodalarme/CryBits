using CryBits.Content.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editors.Modules.Definitions;
using CryBits.Editors.Modules.Tilesets;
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
        Assert.Equal(3, shell.Modules.Count(static module => module.IsDeferred));
        Assert.All(
            shell.Modules.Where(static module => module.IsDeferred),
            module => Assert.Contains("later package", module.PlaceholderLabel, StringComparison.OrdinalIgnoreCase));
        Assert.False(shell.Modules.Single(static module => module.Id == "maps").IsDeferred);
        Assert.False(shell.Modules.Single(static module => module.Id == "definitions").IsDeferred);
        Assert.False(shell.Modules.Single(static module => module.Id == "tilesets").IsDeferred);
        Assert.False(shell.Modules.Single(static module => module.Id == "validation").IsDeferred);
        Assert.False(shell.Modules.Single(static module => module.Id == "publish").IsDeferred);
    }

    [Fact]
    public async Task PublishAssetUploadFailure_ShowsPerAssetStatusAndKeepsTheDraft()
    {
        var gateway = new FakeContentServiceGateway
        {
            BaseSnapshot = EditorTestData.DefinitionBase(),
            TreatAssetsAsStored = false,
        };
        using var shell = CreateShell(gateway, out _, out var dialogs);

        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());
        await shell.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Contains("MissingPayload", shell.AssetUploadSummary, StringComparison.Ordinal);
        Assert.Contains(dialogs.Errors, error => string.Equals(error.Title, "Asset upload failed", StringComparison.Ordinal));
        Assert.True(shell.IsDirty);
        Assert.Equal(0, gateway.PublishCalls);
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
    public async Task SupersededValidation_DoesNotReachTheDiagnosticsPanel()
    {
        var gateway = new FakeContentServiceGateway();
        using var invalidSession = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        invalidSession.Apply(
            new CryBits.Content.Workspace.Editing.AddDefinitionEdit<CryBits.Content.Definitions.ItemDefinition>(
                new CryBits.Content.Definitions.ItemDefinition
                {
                    Id = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition>(
                        Guid.Parse("22222222-0000-0000-0000-0000000000fe")),
                    Name = new CryBits.Content.Localization.LocalizationKey("item.invalid.name"),
                    Icon = new CryBits.Core.Ids.AssetId(Guid.Parse("66666666-0000-0000-0000-0000000000fe")),
                    Kind = CryBits.Content.Definitions.ItemKind.Consumable,
                    Stackable = true,
                    MaxStack = 1,
                    Price = 1,
                }));
        var invalid = await invalidSession.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(invalid.Diagnostics);

        using var validInner = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        var valid = await validInner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.Empty(valid.Diagnostics);

        using var session = new SequencedValidationSession(validInner, invalid, valid);
        var options = new EditorShellOptions
        {
            ServiceAddress = "http://localhost:5180",
            AuditIdentity = "test-editor",
            ValidationDebounce = TimeSpan.Zero,
        };
        using var shell = new ShellViewModel(new FixedEditorSessionFactory(session), new FakeEditorDialogs(), options, new EditorAssetPayloadStore());
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());
        await session.FirstSlowValidationStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);

        await shell.ValidateAsync(TestContext.Current.CancellationToken);

        Assert.Empty(shell.Diagnostics);
        Assert.Equal(0, shell.ErrorCount);
    }

    [Fact]
    public async Task StaleValidationResult_IsNotAppliedAfterANewerRequestStarts()
    {
        var gateway = new FakeContentServiceGateway();
        using var inner = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");
        var current = await inner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.Empty(current.Diagnostics);

        var staleInner = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        staleInner.Apply(
            new CryBits.Content.Workspace.Editing.AddDefinitionEdit<CryBits.Content.Definitions.ItemDefinition>(
                new CryBits.Content.Definitions.ItemDefinition
                {
                    Id = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition>(
                        Guid.Parse("22222222-0000-0000-0000-0000000000fd")),
                    Name = new CryBits.Content.Localization.LocalizationKey("item.stale.name"),
                    Icon = new CryBits.Core.Ids.AssetId(Guid.Parse("66666666-0000-0000-0000-0000000000fd")),
                    Kind = CryBits.Content.Definitions.ItemKind.Consumable,
                    Stackable = true,
                    MaxStack = 1,
                    Price = 1,
                }));
        var stale = await staleInner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(stale.Diagnostics);
        staleInner.Dispose();

        using var session = new GatedValidationSession(inner, stale, current);
        var options = new EditorShellOptions
        {
            ServiceAddress = "http://localhost:5180",
            AuditIdentity = "test-editor",
            ValidationDebounce = TimeSpan.Zero,
        };
        using var shell = new ShellViewModel(new FixedEditorSessionFactory(session), new FakeEditorDialogs(), options, new EditorAssetPayloadStore());

        // The shell captures the context when a pass starts; queueing the continuations exposes the
        // window between "this pass finished" and "its result is applied".
        var context = new ManualSynchronizationContext();
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            var open = shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
            SynchronizationContext.SetSynchronizationContext(previous);
            context.RunUntil(() => open.IsCompleted, TimeSpan.FromSeconds(10));
            await open;

            Assert.Empty(shell.Diagnostics);

            SynchronizationContext.SetSynchronizationContext(context);
            shell.ApplyEdit(EditorTestData.TileEdit(0));
            SynchronizationContext.SetSynchronizationContext(previous);

            // The gated pass is now the newest request; let it finish and queue its continuation.
            session.Gate.TrySetResult();
            await WaitUntilAsync(() => context.Count > 0, TimeSpan.FromSeconds(10));

            // A newer pass starts before the finished stale result is applied.
            SynchronizationContext.SetSynchronizationContext(context);
            var newest = shell.ValidateAsync(TestContext.Current.CancellationToken);
            SynchronizationContext.SetSynchronizationContext(previous);

            Assert.True(context.RunNext());
            Assert.Empty(shell.Diagnostics);
            Assert.Equal(0, shell.ErrorCount);

            context.RunUntil(() => newest.IsCompleted, TimeSpan.FromSeconds(10));
            await newest;

            Assert.Empty(shell.Diagnostics);
            Assert.Equal(0, shell.ErrorCount);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public async Task ApplyThenManualValidate_Completes()
    {
        var gateway = new FakeContentServiceGateway();
        using var shell = CreateShell(gateway, out _);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        await shell.ValidateAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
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
    public async Task NavigateDiagnostic_RevealsTheDefinitionAndTheTileset()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = EditorTestData.DefinitionBase() };
        using var shell = CreateShell(gateway, out _);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        var definitionPath = DocumentPath.Definition(EditorTestData.NpcId);
        shell.SelectedDiagnostic = new DiagnosticItemViewModel(
            new Diagnostic(
                "content.reference.missing-shop",
                DiagnosticSeverity.Error,
                "The shop does not exist.",
                FormattableString.Invariant($"npc/{EditorTestData.NpcId.Value:D}")),
            definitionPath);

        shell.NavigateDiagnosticCommand.Execute(null);

        var definitions = Assert.IsType<DefinitionEditorViewModel>(
            shell.Modules.Single(static module => module.Id == "definitions"));
        Assert.Equal(DefinitionEditorKind.Npc, definitions.SelectedKind);
        Assert.Equal(EditorTestData.NpcId.Value, definitions.SelectedDefinition!.Id);

        var tilesetPath = DocumentPath.Definition(EditorTestData.TilesetId);
        shell.SelectedDiagnostic = new DiagnosticItemViewModel(
            new Diagnostic(
                "tileset.editor.duplicate-tile-index",
                DiagnosticSeverity.Error,
                "The tile index is duplicated.",
                FormattableString.Invariant($"tileset/{EditorTestData.TilesetId.Value:D}")),
            tilesetPath);

        shell.NavigateDiagnosticCommand.Execute(null);

        var tilesets = Assert.IsType<TilesetEditorViewModel>(
            shell.Modules.Single(static module => module.Id == "tilesets"));
        Assert.Equal(EditorTestData.TilesetId.Value, tilesets.SelectedTileset!.Id);
    }

    [Fact]
    public async Task ImportedPayloadReachesTheServiceThroughTheSharedStoreOnPublish()
    {
        var snapshot = EditorTestData.DefinitionBase();
        var gateway = new FakeContentServiceGateway { BaseSnapshot = snapshot };
        var payloads = new EditorAssetPayloadStore();
        var options = EditorTestData.Options();
        using var shell = new ShellViewModel(
            new EditorWorkspaceSessionFactory(gateway, options, payloads),
            new FakeEditorDialogs(),
            options,
            payloads);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        var tilesets = Assert.IsType<TilesetEditorViewModel>(
            shell.Modules.Single(static module => module.Id == "tilesets"));
        ImportedAssetEntry entry = tilesets.Import("page.png", AssetImportTests.Png(32, 32))!;
        var importedHash = entry.Descriptor.ContentHash;
        gateway.MissingAssets.Add(importedHash);

        shell.ApplyEdit(EditorTestData.LocalizationEdit());
        await shell.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Contains(gateway.UploadedAssets, uploaded => uploaded.Hash == importedHash);
        Assert.Contains("1 uploaded", shell.AssetUploadSummary, StringComparison.Ordinal);
        Assert.DoesNotContain(importedHash, gateway.LastAssetHashes);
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
    public async Task ServiceValidationBlocked_RefreshesDiagnosticsAndStoresNoRevision()
    {
        var gateway = new FakeContentServiceGateway
        {
            FailPublishValidation = true,
            ServiceDiagnostics =
            [
                new CryBits.Core.Diagnostics.Diagnostic(
                    "content.test.blocked",
                    CryBits.Core.Diagnostics.DiagnosticSeverity.Error,
                    "The service rejected the draft.",
                    "map/test"),
            ],
        };
        using var shell = CreateShell(gateway, out var _, out var _);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        await shell.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, shell.ErrorCount);
        Assert.Single(shell.Diagnostics);
        Assert.Contains("Publish blocked", shell.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(gateway.Published);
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
        Assert.False(shell.IsDirty);
        Assert.Equal(gateway.Published[0].Revision.Value.ToString("D"), shell.BaseRevisionText);
        Assert.Equal(gateway.Published[0].Revision.Value.ToString("D"), shell.DraftRevisionText);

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

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                Assert.Fail("The condition was not satisfied before the timeout.");
            }

            await Task.Delay(10).ConfigureAwait(false);
        }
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
        var payloads = new EditorAssetPayloadStore();
        factory = new FakeEditorSessionFactory(gateway, payloads);
        dialogs = new FakeEditorDialogs();
        return new ShellViewModel(factory, dialogs, EditorTestData.Options(), payloads);
    }
}
