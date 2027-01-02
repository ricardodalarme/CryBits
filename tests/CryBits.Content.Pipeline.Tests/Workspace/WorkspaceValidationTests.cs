using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies workspace validation, cancellation, and diagnostic navigation.</summary>
public sealed class WorkspaceValidationTests
{
    /// <summary>An untouched fixture base validates cleanly through the workspace.</summary>
    [Fact]
    public void Clean_draft_has_no_errors()
    {
        var workspace = WorkspaceTestData.Open();

        var report = workspace.Validate(TestContext.Current.CancellationToken);

        Assert.True(report.IsValid);
        Assert.False(report.HasErrors);
    }

    /// <summary>Dialogue and quest diagnostic sources resolve to their definition documents.</summary>
    [Fact]
    public void Diagnostics_resolve_dialogue_and_quest_documents()
    {
        var workspace = WorkspaceTestData.Open();
        var dialogueId = ValidationTestData.DialogueId.Value;
        var questId = ValidationTestData.QuestId.Value;

        Assert.True(
            workspace.TryResolveDiagnostic(
                new Diagnostic(
                    ValidationCodes.InvalidDialogue,
                    DiagnosticSeverity.Error,
                    "bad dialogue",
                    $"dialogue/{dialogueId:D}"
                ),
                out var dialoguePath
            )
        );
        Assert.Equal(DocumentPath.Definition(ValidationTestData.DialogueId), dialoguePath);
        Assert.Equal(ContentType.Of<DialogueDefinition>(), dialoguePath.Type);

        Assert.True(
            workspace.TryResolveDiagnostic(
                new Diagnostic(
                    ValidationCodes.InvalidQuest,
                    DiagnosticSeverity.Error,
                    "bad quest",
                    $"quest/{questId:D}"
                ),
                out var questPath
            )
        );
        Assert.Equal(DocumentPath.Definition(ValidationTestData.QuestId), questPath);
        Assert.Equal(ContentType.Of<QuestDefinition>(), questPath.Type);
    }

    /// <summary>Invalid content becomes diagnostics instead of an exception.</summary>
    [Fact]
    public void Invalid_content_returns_diagnostics()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(new AddDefinitionEdit<ItemDefinition>(WorkspaceTestData.NewItem(WorkspaceTestData.MissingKey)));

        var report = workspace.Validate(TestContext.Current.CancellationToken);

        Assert.True(report.HasErrors);
        Assert.Contains(report.Diagnostics, diagnostic => diagnostic.Code == ValidationCodes.MissingKey);
        Assert.True(workspace.HasChanges);
    }

    /// <summary>Validation reports a palette index that the map palette does not define.</summary>
    [Fact]
    public void Invalid_palette_index_is_reported_deterministically()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.PaletteTile(5)
            )
        );

        var first = workspace.Validate(TestContext.Current.CancellationToken);
        var second = workspace.Validate(TestContext.Current.CancellationToken);

        Assert.Contains(first.Diagnostics, diagnostic => diagnostic.Code == ValidationCodes.InvalidPaletteIndex);
        Assert.Equal(first.Diagnostics.Length, second.Diagnostics.Length);
        Assert.Equal(
            first.Diagnostics.Select(static diagnostic => diagnostic.Source).ToArray(),
            second.Diagnostics.Select(static diagnostic => diagnostic.Source).ToArray()
        );
    }

    /// <summary>A cancelled token stops validation before it starts.</summary>
    [Fact]
    public void Cancellation_is_observed()
    {
        var workspace = WorkspaceTestData.Open();
        using var source = new CancellationTokenSource();
        source.Cancel();

#pragma warning disable xUnit1051 // The test deliberately passes an already cancelled token.
        Assert.Throws<OperationCanceledException>(() => workspace.Validate(source.Token));
#pragma warning restore xUnit1051
    }

    /// <summary>Diagnostics resolve to the document an editor should open.</summary>
    [Fact]
    public void Diagnostics_resolve_to_documents()
    {
        var workspace = WorkspaceTestData.Open();
        var item = workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with { MaxStack = 0 };
        workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, item));
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.PaletteTile(5)
            )
        );
        workspace.Apply(new AddDefinitionEdit<ItemDefinition>(WorkspaceTestData.NewItem(WorkspaceTestData.MissingKey)));

        var report = workspace.Validate(TestContext.Current.CancellationToken);

        var itemDiagnostic = Assert.Single(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidMaxStack
        );
        Assert.True(workspace.TryResolveDiagnostic(itemDiagnostic, out var itemPath));
        Assert.Equal(DocumentPath.Definition(ValidationTestData.ItemId), itemPath);

        var chunkDiagnostic = Assert.Single(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidPaletteIndex
        );
        Assert.True(workspace.TryResolveDiagnostic(chunkDiagnostic, out var chunkPath));
        Assert.Equal(DocumentPath.Chunk(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord), chunkPath);

        var keyDiagnostic = Assert.Single(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.MissingKey
        );
        Assert.True(workspace.TryResolveDiagnostic(keyDiagnostic, out var localizationPath));
        Assert.Equal(DocumentPath.Localization("en", WorkspaceTestData.MissingKey), localizationPath);
    }

    /// <summary>A diagnostic with no addressable source is not resolved.</summary>
    [Fact]
    public void Unaddressable_diagnostic_is_not_resolved()
    {
        var workspace = WorkspaceTestData.Open();

        Assert.False(
            workspace.TryResolveDiagnostic(
                new Diagnostic("content.asset.invalid-descriptor", DiagnosticSeverity.Error, "bad", "asset/abc"),
                out _
            )
        );
        Assert.False(
            workspace.TryResolveDiagnostic(
                new Diagnostic("content.unknown", DiagnosticSeverity.Error, "bad", null),
                out _
            )
        );
    }

    /// <summary>Validation reads the draft without changing the workspace state.</summary>
    [Fact]
    public void Validation_does_not_change_the_workspace()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.PaletteTile(5)
            )
        );

        var dirty = workspace.DirtyDocuments.ToArray();
        _ = workspace.Validate(TestContext.Current.CancellationToken);

        Assert.Equal(dirty, workspace.DirtyDocuments);
        Assert.True(workspace.HasChanges);
        Assert.True(workspace.CanUndo);
    }
}
