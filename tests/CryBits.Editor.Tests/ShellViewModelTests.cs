using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Ui.Problems;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>
/// The shell view model: navigation, workspace state, diagnostics, and the publish commands.
/// </summary>
public sealed class ShellViewModelTests
{
    [Fact]
    public async Task Modules_ContainEveryEditorInShellOrder()
    {
        var gateway = new FakeContentStore();
        using var editor = CreateEditor();
        var store = new FakeContentStore();
        var shell = await editor.ShowAsync(
            EditorTestData.Folder(),
            new ProjectSession(store.BaseSnapshot, store),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(8, shell.Modules.Count);
        Assert.Equal(
            ["maps", "definitions", "tilesets", "animations", "assets", "localization", "rules", "validation"],
            shell.Modules.Select(static module => module.Id)
        );
    }

    [Fact]
    public async Task ApplyUndoRedo_UpdatesDirtyDiffAndCommands()
    {
        var gateway = new FakeContentStore();
        using var editor = CreateEditor();
        var shell = await editor.ShowAsync(
            EditorTestData.Folder(),
            new ProjectSession(gateway.BaseSnapshot, gateway),
            TestContext.Current.CancellationToken
        );

        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        Assert.True(shell.Checking.IsDirty);
        Assert.True(shell.UndoCommand.CanExecute(null));
        Assert.Equal(1, shell.Checking.UnsavedCount);

        shell.UndoCommand.Execute(null);

        Assert.False(shell.Checking.IsDirty);
        Assert.False(shell.UndoCommand.CanExecute(null));
        Assert.True(shell.RedoCommand.CanExecute(null));
        Assert.Equal(0, shell.Checking.UnsavedCount);

        shell.RedoCommand.Execute(null);

        Assert.True(shell.Checking.IsDirty);
        Assert.Equal(1, shell.Checking.UnsavedCount);

        shell.RevertCommand.Execute(null);

        Assert.False(shell.Checking.IsDirty);
        Assert.Equal(0, shell.Checking.UnsavedCount);
    }

    [Fact]
    public async Task SupersededValidation_DoesNotReachTheDiagnosticsPanel()
    {
        var gateway = new FakeContentStore();
        using var invalidSession = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        invalidSession.Apply(
            new Content.Pipeline.Workspace.Editing.AddDefinitionEdit<ItemDefinition>(
                new ItemDefinition
                {
                    Id = new ContentId<ItemDefinition>(Guid.Parse("22222222-0000-0000-0000-0000000000fe")),
                    Name = new Content.Localization.LocalizationKey("item.invalid.name"),
                    Icon = new AssetId(Guid.Parse("66666666-0000-0000-0000-0000000000fe")),
                    Kind = ItemKind.Consumable,
                    Stackable = true,
                    MaxStack = 1,
                    Price = 1,
                }
            )
        );
        var invalid = await invalidSession.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(invalid.Diagnostics);

        using var validInner = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        var valid = await validInner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.Empty(valid.Diagnostics);

        using var session = new SequencedValidationSession(validInner, invalid, valid);
        var options = new EditorShellOptions { ValidationDebounce = TimeSpan.Zero };
        using var editor = new EditorViewModel(new FakeEditorDialogs(), options);
        var shell = await editor.ShowAsync(EditorTestData.Folder(), session, TestContext.Current.CancellationToken);
        shell.ApplyEdit(EditorTestData.LocalizationEdit());
        await session.FirstSlowValidationStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken
        );

        await shell.Checking.ValidateAsync(TestContext.Current.CancellationToken);

        Assert.Empty(shell.Checking.Diagnostics);
        Assert.Equal(0, shell.Checking.ErrorCount);
    }

    [Fact]
    public async Task StaleValidationResult_IsNotAppliedAfterANewerRequestStarts()
    {
        var gateway = new FakeContentStore();
        using var inner = new ProjectSession(EditorTestData.MapBase(), gateway);
        var current = await inner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.Empty(current.Diagnostics);

        var staleInner = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        staleInner.Apply(
            new Content.Pipeline.Workspace.Editing.AddDefinitionEdit<ItemDefinition>(
                new ItemDefinition
                {
                    Id = new ContentId<ItemDefinition>(Guid.Parse("22222222-0000-0000-0000-0000000000fd")),
                    Name = new Content.Localization.LocalizationKey("item.stale.name"),
                    Icon = new AssetId(Guid.Parse("66666666-0000-0000-0000-0000000000fd")),
                    Kind = ItemKind.Consumable,
                    Stackable = true,
                    MaxStack = 1,
                    Price = 1,
                }
            )
        );
        var stale = await staleInner.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(stale.Diagnostics);
        staleInner.Dispose();

        using var session = new GatedValidationSession(inner, stale, current);
        var options = new EditorShellOptions { ValidationDebounce = TimeSpan.Zero };
        using var editor = new EditorViewModel(new FakeEditorDialogs(), options);

        // The shell captures the context when a pass starts; queueing the continuations exposes the
        // window between "this pass finished" and "its result is applied".
        var context = new ManualSynchronizationContext();
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            var open = editor.ShowAsync(EditorTestData.Folder(), session, TestContext.Current.CancellationToken);
            SynchronizationContext.SetSynchronizationContext(previous);
            context.RunUntil(() => open.IsCompleted, TimeSpan.FromSeconds(10));
            var shell = await open;

            Assert.Empty(shell.Checking.Diagnostics);

            SynchronizationContext.SetSynchronizationContext(context);
            shell.ApplyEdit(EditorTestData.TileEdit(0));
            SynchronizationContext.SetSynchronizationContext(previous);

            // The gated pass is now the newest request; let it finish and queue its continuation.
            session.Gate.TrySetResult();
            await WaitUntilAsync(() => context.Count > 0, TimeSpan.FromSeconds(10));

            // A newer pass starts before the finished stale result is applied.
            SynchronizationContext.SetSynchronizationContext(context);
            var newest = shell.Checking.ValidateAsync(TestContext.Current.CancellationToken);
            SynchronizationContext.SetSynchronizationContext(previous);

            Assert.True(context.RunNext());
            Assert.Empty(shell.Checking.Diagnostics);
            Assert.Equal(0, shell.Checking.ErrorCount);

            context.RunUntil(() => newest.IsCompleted, TimeSpan.FromSeconds(10));
            await newest;

            Assert.Empty(shell.Checking.Diagnostics);
            Assert.Equal(0, shell.Checking.ErrorCount);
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
        using var editor = CreateEditor();
        var shell = await editor.ShowAsync(
            EditorTestData.Folder(),
            new ProjectSession(gateway.BaseSnapshot, gateway),
            TestContext.Current.CancellationToken
        );
        shell.ApplyEdit(EditorTestData.LocalizationEdit());

        await shell
            .Checking.ValidateAsync(TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task NavigateDiagnostic_SelectsTheOwningModuleAndDocument()
    {
        var gateway = new FakeContentStore();
        using var editor = CreateEditor();
        var shell = await editor.ShowAsync(
            EditorTestData.Folder(),
            new ProjectSession(gateway.BaseSnapshot, gateway),
            TestContext.Current.CancellationToken
        );
        var path = DocumentPath.Localization("en", EditorTestData.Key);
        shell.Checking.SelectedDiagnostic = new DiagnosticItemViewModel(
            new Diagnostic(
                "content.localization.missing",
                DiagnosticSeverity.Warning,
                "Missing text.",
                "item.test.name"
            ),
            path
        );

        shell.Checking.Navigate(shell.Checking.SelectedDiagnostic!);

        Assert.Equal("localization", shell.SelectedModule?.Id);
        Assert.Contains("localization/en/item.test.name", shell.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NavigateDiagnostic_RevealsTheDefinitionAndTheTileset()
    {
        var gateway = new FakeContentStore { BaseSnapshot = EditorTestData.DefinitionBase() };
        using var editor = CreateEditor();
        var shell = await editor.ShowAsync(
            EditorTestData.Folder(),
            new ProjectSession(gateway.BaseSnapshot, gateway),
            TestContext.Current.CancellationToken
        );

        var definitionPath = DocumentPath.Definition(EditorTestData.NpcId);
        shell.Checking.SelectedDiagnostic = new DiagnosticItemViewModel(
            new Diagnostic(
                "content.reference.missing-shop",
                DiagnosticSeverity.Error,
                "The shop does not exist.",
                FormattableString.Invariant($"npc/{EditorTestData.NpcId.Value:D}")
            ),
            definitionPath
        );

        shell.Checking.Navigate(shell.Checking.SelectedDiagnostic!);

        var definitions = Assert.IsType<DefinitionEditorViewModel>(
            shell.Modules.Single(static module => module.Id == "definitions")
        );
        Assert.Equal(ContentType.Of<NpcDefinition>(), definitions.SelectedKind);
        Assert.Equal(EditorTestData.NpcId.Value, definitions.SelectedDefinition!.Id);

        var tilesetPath = DocumentPath.Definition(EditorTestData.TilesetId);
        shell.Checking.SelectedDiagnostic = new DiagnosticItemViewModel(
            new Diagnostic(
                "tileset.editor.duplicate-tile-index",
                DiagnosticSeverity.Error,
                "The tile index is duplicated.",
                FormattableString.Invariant($"tileset/{EditorTestData.TilesetId.Value:D}")
            ),
            tilesetPath
        );

        shell.Checking.Navigate(shell.Checking.SelectedDiagnostic!);

        var tilesets = Assert.IsType<TilesetEditorViewModel>(
            shell.Modules.Single(static module => module.Id == "tilesets")
        );
        Assert.Equal(EditorTestData.TilesetId.Value, tilesets.SelectedTileset!.Id);
    }

    [Fact]
    public async Task Dispose_ReleasesTheOpenSession()
    {
        var gateway = new FakeContentStore();
        using var editor = CreateEditor();
        var shell = await editor.ShowAsync(
            EditorTestData.Folder(),
            new ProjectSession(gateway.BaseSnapshot, gateway),
            TestContext.Current.CancellationToken
        );

        editor.Dispose();

        Assert.Null(editor.Workspace);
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

    private static EditorViewModel CreateEditor() => new(new FakeEditorDialogs(), EditorTestData.Options());
}
