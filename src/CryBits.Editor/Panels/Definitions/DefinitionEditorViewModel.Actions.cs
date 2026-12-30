using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Panels.Definitions.Kinds;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class DefinitionEditorViewModel
{
    /// <summary>Attaches a workspace session and loads the draft.</summary>
    public override void AttachSession(IProjectSession session)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (ReferenceEquals(_session, session))
        {
            Reload();
            return;
        }

        DetachSession();
        _session = session;
        _session.StateChanged += OnSessionStateChanged;
        foreach (var editor in _editors.Values)
        {
            editor.Attach(session);
        }

        Reload();
    }

    /// <summary>Detaches the current session, if any.</summary>
    public void DetachSession()
    {
        _session?.StateChanged -= OnSessionStateChanged;
        _session = null;

        foreach (var editor in _editors.Values)
        {
            editor.Attach(null);
            editor.Clear();
        }

        foreach (var type in _editors.Keys.Where(static type => !type.IsBuiltIn).ToArray())
        {
            Remove(type);
        }

        _draft = null;
        _kinds.Clear();
        _kinds.AddRange(BuiltInKinds);
        if (!_kind.IsBuiltIn)
        {
            _kind = ContentType.Of<ItemDefinition>();
            OnPropertyChanged(nameof(SelectedKind));
            RaiseKindChanged();
        }

        Tree.Show(_catalog, _kinds, _kind);
        OnPropertyChanged(nameof(Kinds));
        OnPropertyChanged(nameof(SelectedKindIndex));
        _loadedDefinition = null;
        _definitions.Clear();
        _selected = null;
        OnPropertyChanged(nameof(SelectedDefinition));
        _diagnostics = [];
        RaiseDiagnosticsChanged();
        RaiseCommandStates();
    }

    /// <summary>Starts a new definition of the selected kind.</summary>
    public void StartNew()
    {
        if (_draft is null)
        {
            Status = "Open a workspace before creating a definition.";
            return;
        }

        Flush();
        _selected = null;
        OnPropertyChanged(nameof(SelectedDefinition));
        LoadNewForm();
        Status = _newHint = FormattableString.Invariant($"New {SourcePrefix} definition. Fill the fields to add it.");
        RaiseCommandStates();
    }

    /// <summary>Commits any pending edits; forms stage each edit as it is made.</summary>
    public void Save()
    {
        if (_session is null || _draft is null)
        {
            Status = "Open a workspace before editing.";
            return;
        }

        Status = Current.Commit();
        RefreshDiagnostics();
    }

    /// <summary>Stages what the active editor holds but has not written, such as dialogue rows.</summary>
    public void CommitActive()
    {
        if (Current.CommitPending() is { } message)
        {
            Status = message;
        }

        RefreshDiagnostics();
    }

    /// <summary>Writes what is typed but not written yet.</summary>
    public void Flush()
    {
        if (_session is null || _flushing)
        {
            return;
        }

        _flushing = true;
        try
        {
            Current.Flush();
        }
        finally
        {
            _flushing = false;
        }
    }

    private void NewFromPreset()
    {
        Search = string.Empty;
        Add(SelectedPreset.Template with { }, SelectedPreset.Name);
    }

    private void Duplicate()
    {
        Flush();
        if (SelectedDefinition is { } selection && FindDefinition(selection) is { } definition)
        {
            Search = string.Empty;
            Add(definition, selection.Label + " copy");
        }
    }

    // A copy with its own name, as one step to undo.
    private void Add(object template, string name)
    {
        if (_session is null || _draft is null)
        {
            return;
        }

        // Two with one name cannot be told apart where one is chosen.
        var stem = name;
        for (var number = 2; _definitions.Any(entry => entry.Label == name); number++)
        {
            name = FormattableString.Invariant($"{stem} {number}");
        }

        var (id, edits) = DefinitionCopies.Of(template, _kind, _draft.Localization, name);
        _session.ApplyAll(edits);
        Reload(reloadForm: false);
        SelectedDefinition = _definitions.FirstOrDefault(entry => entry.Id == id) ?? SelectedDefinition;
        Status = FormattableString.Invariant($"Added {name}.");
        RaiseEditStaged();
    }

    private async Task RequestDeleteAsync()
    {
        if (_draft is null || SelectedDefinition is not { } selection)
        {
            Delete();
            return;
        }

        var usedBy = DefinitionNames.UsesOf(_draft, _kind, selection.Id);
        if (await ConfirmDeleteAsync(selection.Label, _kind.Title.ToLowerInvariant(), usedBy).ConfigureAwait(true))
        {
            Delete();
        }
    }

    /// <summary>Stages a remove edit for the selected definition.</summary>
    public void Delete()
    {
        if (_session is null || SelectedDefinition is not { } selection)
        {
            Status = "Select a definition to remove.";
            return;
        }

        try
        {
            if (_session.TryGetDraftSnapshot(out var content))
            {
                _session.ApplyAll(ContentReferences.Removal(content, _kind, selection.Id));
            }
            else
            {
                _session.Apply(DefinitionEdit.Remove(_kind, selection.Id));
            }

            Status = FormattableString.Invariant($"Staged removal of {selection.Label}.");
            RaiseEditStaged();
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachSession();
        foreach (var type in _editors.Keys.ToArray())
        {
            Remove(type);
        }
    }

    private DefinitionEditor Editor(ContentType type)
    {
        if (_editors.TryGetValue(type, out var editor))
        {
            return editor;
        }

        var kind = _catalog.For(type);
        editor = kind.Editor(_context, kind);
        editor.EditStaged += OnEditStaged;
        editor.StateChanged += OnEditorStateChanged;
        editor.Attach(_session);
        _editors.Add(type, editor);
        return editor;
    }

    private void Remove(ContentType type)
    {
        var editor = _editors[type];
        editor.EditStaged -= OnEditStaged;
        editor.StateChanged -= OnEditorStateChanged;
        editor.Attach(null);
        editor.Dispose();
        _editors.Remove(type);
    }

    private void Navigate(DocumentPath path)
    {
        if (Navigator is { } navigate)
        {
            navigate(path);
        }
        else if (Handles(path))
        {
            Select(path);
        }
    }
}
