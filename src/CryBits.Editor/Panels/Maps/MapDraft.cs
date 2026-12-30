using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Maps;

/// <summary>
/// The workspace draft the Maps module reads and edits: the session, the maps and the open map.
/// </summary>
public sealed class MapDraft
{
    private readonly Action<string> _report;

    internal MapDraft(Action<string> report)
    {
        _report = report;
    }

    /// <summary>Raised when the session changed or another map was asked for.</summary>
    internal event Action? Changed;

    /// <summary>Raised after an edit of this module reached the session.</summary>
    internal event Action? Staged;

    internal void RaiseStaged() => Staged?.Invoke();

    /// <summary>The current draft map, or <see langword="null"/> when the draft has none.</summary>
    public MapContent? Map { get; private set; }

    /// <summary>The maps currently in the draft.</summary>
    public ImmutableArray<MapId> MapIds { get; private set; } = [];

    /// <summary>The revision the current draft materializes under.</summary>
    public ContentRevision Revision { get; private set; } = ContentRevision.Empty;

    /// <summary>What to call a file in the pickers.</summary>
    public Func<AssetId, string?>? AssetName { get; set; }

    internal IProjectSession? Session { get; private set; }

    internal ImmutableArray<MapContent> Maps { get; private set; } = [];

    internal DefinitionSet Definitions { get; private set; } = DefinitionSet.Empty;

    internal LocalizationSet Localization { get; private set; } = LocalizationSet.Empty;

    internal AssetCatalog Assets { get; private set; } = AssetCatalog.Empty;

    internal MapId SelectedMapId { get; set; } = MapId.Empty;

    /// <summary>Selects one map of the draft.</summary>
    /// <param name="id">The map identity.</param>
    public void SelectMap(MapId id)
    {
        SelectedMapId = id;
        Changed?.Invoke();
    }

    /// <summary>Stages a multi-document operation as one undo step, or nothing when a step is rejected.</summary>
    /// <param name="edits">The edits to apply in order.</param>
    /// <param name="coalesceWithPrevious">
    /// Whether the operation continues an open stroke group.
    /// </param>
    /// <returns><see langword="true"/> when every step was staged.</returns>
    public bool ApplySequence(ImmutableArray<WorkspaceEdit> edits, bool coalesceWithPrevious = false)
    {
        if (edits.IsDefaultOrEmpty)
        {
            return false;
        }

        if (Session is null)
        {
            Report("Open a workspace before editing.");
            return false;
        }

        try
        {
            Session.ApplyAll(edits, coalesceWithPrevious);
            Report("Edit staged.");
            RaiseStaged();
            return true;
        }
        catch (ArgumentException exception)
        {
            Report(exception.Message);
            return false;
        }
    }

    internal bool Apply(WorkspaceEdit edit, bool coalesce)
    {
        if (Session is null)
        {
            Report("Open a workspace before editing.");
            return false;
        }

        try
        {
            var before = Session.Diff();
            Session.Apply(edit, coalesce);
            var after = Session.Diff();
            if (before.Changes.SequenceEqual(after.Changes))
            {
                Report("No change.");
                return false;
            }

            Report("Edit staged.");
            RaiseStaged();
            return true;
        }
        catch (ArgumentException exception)
        {
            Report(exception.Message);
            return false;
        }
    }

    /// <summary>Shows a message on the module's status line.</summary>
    internal void Report(string message) => _report(message);

    internal string Text(LocalizationKey key) => Localization.Get(key);

    internal int IndexOfMap(MapId id) => MapIds.IndexOf(id);

    internal void Attach(IProjectSession session)
    {
        if (!ReferenceEquals(Session, session))
        {
            Session = session;
            Session.StateChanged += OnSessionStateChanged;
        }

        Changed?.Invoke();
    }

    internal void Unsubscribe()
    {
        Session?.StateChanged -= OnSessionStateChanged;
        Session = null;
    }

    /// <summary>Drops the maps. The open map stays wanted, so the next snapshot can return to it.</summary>
    internal void Forget()
    {
        Map = null;
        Maps = [];
        MapIds = [];
    }

    internal void Load(ContentSnapshot snapshot)
    {
        Revision = snapshot.Revision;
        Definitions = snapshot.Definitions;
        Localization = snapshot.Localization;
        Assets = snapshot.Assets;
        Maps = [.. snapshot.Maps.Items];
        MapIds = [.. Maps.Select(static map => map.Definition.Id)];

        MapContent? selected = null;
        if (!SelectedMapId.IsEmpty)
        {
            snapshot.Maps.TryGet(SelectedMapId, out selected);
        }

        Map = selected ?? (snapshot.Maps.Items.Count > 0 ? snapshot.Maps.Items[0] : null);
        SelectedMapId = Map?.Definition.Id ?? MapId.Empty;
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Changed?.Invoke();
}
