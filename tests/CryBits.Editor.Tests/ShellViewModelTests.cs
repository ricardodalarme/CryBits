using CryBits.Content.Definitions;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>
/// The shell view model: navigation, workspace state, diagnostics, and the publish commands.
/// </summary>
public sealed class ShellViewModelTests
{
    [Fact]
    public void Modules_ContainEveryEditorInShellOrder()
    {
        var gateway = new FakeContentStore();
        using var shell = CreateShell(gateway);

        Assert.Equal(8, shell.Modules.Count);
        Assert.Equal(
            ["maps", "definitions", "tilesets", "assets", "animations", "localization", "rules", "validation"],
            shell.Modules.Select(static module => module.Id));
    }

    [Fact]
    public async Task ApplyUndoRedo_UpdatesDirtyDiffAndCommands()
    {
        var gateway = new FakeContentStore();
        using var shell = CreateShell(gateway);
        await shell.ShowAsync(new EditorWorkspaceSession(gateway.BaseSnapshot, gateway), "test", TestContext.Current.CancellationToken);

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
        var gateway = new FakeContentStore();
        using var invalidSession = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        invalidSession.Apply(
            new CryBits.Content.Pipeline.Workspace.Editing.AddDefinitionEdit<CryBits.Content.Definitions.ItemDefinition>(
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

        using var validInner = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        var valid = await validInner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.Empty(valid.Diagnostics);

        using var session = new SequencedValidationSession(validInner, invalid, valid);
        var options = new EditorShellOptions
        {
            ValidationDebounce = TimeSpan.Zero,
        };
        using var shell = new ShellViewModel(new FakeEditorDialogs(), options);
        await shell.ShowAsync(session, "test", TestContext.Current.CancellationToken);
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
        var gateway = new FakeContentStore();
        using var inner = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);
        var current = await inner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.Empty(current.Diagnostics);

        var staleInner = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        staleInner.Apply(
            new CryBits.Content.Pipeline.Workspace.Editing.AddDefinitionEdit<CryBits.Content.Definitions.ItemDefinition>(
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
            ValidationDebounce = TimeSpan.Zero,
        };
        using var shell = new ShellViewModel(new FakeEditorDialogs(), options);

        // The shell captures the context when a pass starts; queueing the continuations exposes the
        // window between "this pass finished" and "its result is applied".
        var context = new ManualSynchronizationContext();
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            var open = shell.ShowAsync(session, "test", TestContext.Current.CancellationToken);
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
        var gateway = new FakeContentStore();
        using var shell = CreateShell(gateway);
        await shell.ShowAsync(new EditorWorkspaceSession(gateway.BaseSnapshot, gateway), "test", TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        await shell.ValidateAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task NavigateDiagnostic_SelectsTheOwningModuleAndDocument()
    {
        var gateway = new FakeContentStore();
        using var shell = CreateShell(gateway);
        await shell.ShowAsync(new EditorWorkspaceSession(gateway.BaseSnapshot, gateway), "test", TestContext.Current.CancellationToken);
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
        var gateway = new FakeContentStore { BaseSnapshot = EditorTestData.DefinitionBase() };
        using var shell = CreateShell(gateway);
        await shell.ShowAsync(new EditorWorkspaceSession(gateway.BaseSnapshot, gateway), "test", TestContext.Current.CancellationToken);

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
        Assert.Equal(ContentType.Of<NpcDefinition>(), definitions.SelectedKind);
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
    public async Task Dispose_ReleasesTheOpenSession()
    {
        var gateway = new FakeContentStore();
        var shell = CreateShell(gateway);
        await shell.ShowAsync(new EditorWorkspaceSession(gateway.BaseSnapshot, gateway), "test", TestContext.Current.CancellationToken);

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

    private static ShellViewModel CreateShell(FakeContentStore gateway) => CreateShell(gateway, out _);

    private static ShellViewModel CreateShell(FakeContentStore gateway, out FakeEditorDialogs dialogs)
    {
        dialogs = new FakeEditorDialogs();
        return new ShellViewModel(dialogs, EditorTestData.Options());
    }
}
