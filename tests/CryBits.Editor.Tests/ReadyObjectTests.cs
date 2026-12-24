using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Validation;
using CryBits.Core.Math;
using CryBits.Editor.Folders;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Services;

namespace CryBits.Editor.Tests;

/// <summary>Ready-made objects placed in the editor must be valid and come back from the project folder.</summary>
public sealed class ReadyObjectTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Theory]
    [InlineData(ReadyObjectKind.Chest)]
    [InlineData(ReadyObjectKind.Sign)]
    [InlineData(ReadyObjectKind.Spikes)]
    [InlineData(ReadyObjectKind.LockedDoor)]
    [InlineData(ReadyObjectKind.Lever)]
    [InlineData(ReadyObjectKind.Gate)]
    [InlineData(ReadyObjectKind.Welcome)]
    public async Task An_object_is_placed_saved_and_removed_across_reopening(ReadyObjectKind kind)
    {
        var events = Events();
        var placed = Placed();
        var warnings = Problems();
        var tile = new TilePosition(2, 2);
        var form = new ReadyObject(kind)
        {
            Item = ProjectFolder.Open(_game).Snapshot.Definitions.Items.Items[0].Id,
            Text = "Hello there.",
            Switch = "north gate",
        };

        await Save(content =>
        {
            var (edits, problem) = ReadyObjects.Place(content, content.Maps.Items[0].Definition, tile, form);
            Assert.Null(problem);
            return edits;
        });

        Assert.Equal(events + 1, Events());
        Assert.Equal(placed + 1, Placed());
        Assert.Equal(warnings, Problems());

        await Save(content => ReadyObjects.Remove(content, content.Maps.Items[0].Definition, tile));

        Assert.Equal(events, Events());
        Assert.Equal(placed, Placed());
    }

    [Fact]
    public void A_chest_without_content_is_refused()
    {
        var content = ProjectFolder.Open(_game).Snapshot;

        var (edits, problem) = ReadyObjects.Place(
            content, content.Maps.Items[0].Definition, new TilePosition(2, 2), new ReadyObject(ReadyObjectKind.Chest));

        Assert.Empty(edits);
        Assert.NotNull(problem);
    }

    [Fact]
    public void The_object_tool_places_one_per_click_and_removes_the_selected_one()
    {
        var folder = ProjectFolder.Open(_game);
        using var session = new EditorWorkspaceSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var editor = new MapEditorViewModel();
        editor.AttachSession(session);
        _ = editor.BuildFrame(640, 480);
        editor.ActiveTool = MapToolKind.Object;
        editor.ObjectKindIndex = (int)ReadyObjectKind.Sign;

        Assert.True(editor.ApplyToolAt(70, 70, beginStroke: true), editor.Status);
        Assert.False(editor.ApplyToolAt(200, 200, beginStroke: false));
        Assert.True(editor.HasObjectSelection is false);

        editor.ActiveTool = MapToolKind.Select;
        editor.ApplyToolAt(70, 70, beginStroke: true);
        Assert.True(editor.HasObjectSelection);
        editor.RemoveSelectedObjectCommand.Execute(null);
        Assert.False(editor.HasObjectSelection);
    }

    private int Events() => ProjectFolder.Open(_game).Snapshot.Definitions.Events.Items.Count;

    private int Placed() => ProjectFolder.Open(_game).Snapshot.Maps.Items[0].Definition.Events.Length;

    private int Problems() => ContentValidator.Validate(ProjectFolder.Open(_game).Snapshot).Diagnostics.Count;

    private async Task Save(
        Func<ContentSnapshot, IReadOnlyList<WorkspaceEdit>> edits)
    {
        var folder = ProjectFolder.Open(_game);
        using var session = new EditorWorkspaceSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        session.ApplyAll([.. edits(folder.Snapshot)], false);
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.True(saved.Outcome == EditorSaveOutcome.Saved, string.Join("; ", ContentValidator.Validate(session.TryGetDraftSnapshot(out var draft) ? draft : folder.Snapshot).Diagnostics.Select(static d => d.Message)));
    }
}
