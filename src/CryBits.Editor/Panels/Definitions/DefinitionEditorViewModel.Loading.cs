using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class DefinitionEditorViewModel
{
    private string _newHint = string.Empty;

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload(reloadForm: false);

    private void OnEditStaged(object? sender, EventArgs e)
    {
        RefreshDiagnostics();
        RaiseEditStaged();
        if (Status == _newHint && !IsNewSelection)
        {
            Status = string.Empty;
        }
    }

    private void OnEditorStateChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsNewSelection));
        RefreshDiagnostics();
    }

    private void Reload() => Reload(reloadForm: true);

    private void SynchronizeModuleKinds()
    {
        var catalogs = _draft?.Definitions.ModuleCatalogs.ToArray() ?? [];
        var next = new List<ContentType>(BuiltInKinds.Count + catalogs.Length);
        next.AddRange(BuiltInKinds);
        next.AddRange(
            catalogs
                .Select(static catalog => ContentType.Of(catalog.DefinitionType))
                .OrderBy(static kind => kind.Name, StringComparer.Ordinal)
        );
        if (_kinds.SequenceEqual(next))
        {
            return;
        }

        foreach (var type in _editors.Keys.Where(type => !next.Contains(type)).ToArray())
        {
            Remove(type);
        }

        if (!next.Contains(_kind))
        {
            _kind = next[0];
            OnPropertyChanged(nameof(SelectedKind));
            RaiseKindChanged();
        }

        _kinds.Clear();
        _kinds.AddRange(next);
        Tree.Show(_catalog, _kinds, _kind);
        OnPropertyChanged(nameof(Kinds));
        OnPropertyChanged(nameof(SelectedKindIndex));
    }

    private void Reload(bool reloadForm)
    {
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot) ? snapshot : null;

        SynchronizeModuleKinds();
        var applying = Current.IsApplying;
        var previousId = _selected?.Id ?? (applying && Current.Id != Guid.Empty ? Current.Id : null);
        var keepNewForm = !reloadForm && IsNewSelection && _selected is null;

        _reloading = true;
        try
        {
            _definitions.Clear();
            if (_draft is not null)
            {
                PopulateEntries(_draft);
                for (var index = _definitions.Count - 1; index >= 0; index--)
                {
                    // The one being edited stays, whatever its name becomes.
                    if (
                        !_definitions[index].Label.Contains(_search, StringComparison.CurrentCultureIgnoreCase)
                        && _definitions[index].Id != previousId
                    )
                    {
                        _definitions.RemoveAt(index);
                    }
                }
            }
        }
        finally
        {
            _reloading = false;
        }

        var current = previousId is { } id ? _definitions.FirstOrDefault(entry => entry.Id == id) : null;
        if (current is null && !applying && !keepNewForm)
        {
            current = _definitions.FirstOrDefault();
        }

        var selectionChanged = current?.Id != _selected?.Id;
        if (current is not null || applying)
        {
            _selected = current;
            OnPropertyChanged(nameof(SelectedDefinition));
        }
        else if (!keepNewForm)
        {
            _selected = null;
            OnPropertyChanged(nameof(SelectedDefinition));
        }

        OnPropertyChanged(nameof(IsNewSelection));

        if (applying)
        {
            RefreshDiagnostics();
            RaiseCommandStates();
            return;
        }

        if (_selected is null)
        {
            if (reloadForm || !keepNewForm)
            {
                LoadNewForm();
            }
            else
            {
                Current.Sync(_draft, null);
            }
        }
        else
        {
            var definition = FindDefinition(_selected);
            if (definition is null)
            {
                _selected = null;
                OnPropertyChanged(nameof(SelectedDefinition));
                LoadNewForm();
            }
            else if (reloadForm || selectionChanged || !ReferenceEquals(definition, _loadedDefinition))
            {
                LoadForm(definition);
            }
            else
            {
                Current.Sync(_draft, definition);
            }
        }

        RefreshDiagnostics();
        RaiseCommandStates();
    }

    private void PopulateEntries(ContentSnapshot draft)
    {
        var subtitle = _catalog.For(_kind).Subtitle;
        foreach (var definition in _kind.Items(draft.Definitions))
        {
            var id = _kind.IdOf(definition);
            var label = definition is DialogueDefinition dialogue
                ? DialogueLabel.For(dialogue, draft.Localization)
                : DefinitionLabel.For(id, DefinitionForm.ReadName(definition), draft.Localization);
            _definitions.Add(
                new DefinitionListEntry(_kind, id, label) { Subtitle = subtitle?.Invoke(definition, draft) ?? "" }
            );
        }
    }

    private object? FindDefinition(DefinitionListEntry entry) =>
        _draft is null
            ? null
            : _kind.Items(_draft.Definitions).FirstOrDefault(definition => _kind.IdOf(definition) == entry.Id);

    private void LoadFormForSelection()
    {
        if (_draft is null)
        {
            RefreshDiagnostics();
            return;
        }

        if (_selected is null || FindDefinition(_selected) is not { } definition)
        {
            LoadNewForm();
            return;
        }

        LoadForm(definition);
    }

    private void LoadForm(object definition)
    {
        _loadedDefinition = definition;
        Current.Load(definition, _draft!);
        RefreshDiagnostics();
    }

    private void LoadNewForm()
    {
        if (_draft is null)
        {
            return;
        }

        _loadedDefinition = null;
        Current.StartNew(_draft);
        OnPropertyChanged(nameof(IsNewSelection));
        RefreshDiagnostics();
    }

    private void RefreshDiagnostics()
    {
        var editor = Current;
        var id = editor.Id;
        var source = id == Guid.Empty ? null : FormattableString.Invariant($"{SourcePrefix}/{id:D}");

        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        foreach (var issue in editor.Issues)
        {
            builder.Add(
                new Diagnostic(
                    issue.Code,
                    issue.Code == DefinitionFormIssue.InvalidValue
                        ? DiagnosticSeverity.Error
                        : DiagnosticSeverity.Warning,
                    issue.Message,
                    source
                )
            );
        }

        _diagnostics = builder.ToImmutable();
        if (_draft is not null)
        {
            editor.Refresh(_draft);
            var definition = _selected is null ? null : FindDefinition(_selected);
            Header.Show(_kind, definition, _selected?.Label, _context.AssetThumbnail, _draft);
        }

        OnPropertyChanged(nameof(EditorDiagnostics));
        RaiseDiagnosticsChanged();
    }

    private void RaiseKindChanged()
    {
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(Inspector));
        OnPropertyChanged(nameof(InspectorWidth));
        OnPropertyChanged(nameof(CanFilter));
        OnPropertyChanged(nameof(Filter));
        OnPropertyChanged(nameof(HasPresets));
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(SearchHint));
        OnPropertyChanged(nameof(SourcePrefix));
    }

    private void RaiseCommandStates()
    {
        NewFromPresetCommand.RaiseCanExecuteChanged();
        DuplicateCommand.RaiseCanExecuteChanged();
        NewCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }
}
