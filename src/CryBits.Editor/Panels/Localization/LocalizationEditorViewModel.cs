using System.Collections.Immutable;
using Avalonia.Threading;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Localization;

/// <summary>
/// The Localization module: the locales, the key table of one and the selected entry.
/// </summary>
/// <remarks>
/// Every add, update, and remove is a typed <see cref="SetLocalizationEdit"/> applied through
/// <see cref="IProjectSession"/>, so undo and redo carry localization changes.
/// </remarks>
public sealed class LocalizationEditorViewModel : EditorModuleViewModel, IDisposable
{
    private IProjectSession _session;
    private ContentSnapshot _draft = ContentSnapshot.Empty;
    private string _selectedLocale = "en";
    private string _selectedKey = string.Empty;
    private LocalizationEntryRow? _selectedEntry;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;

    /// <summary>Creates the Localization module.</summary>
    public LocalizationEditorViewModel(IProjectSession session)
        : base("localization", "Localization", "Translate the texts of your game.")
    {
        _session = session;
        Locales = new LocaleListViewModel(OpenLocale, () => Dialogs);
        Keys = new KeyTableViewModel(row => SelectedEntry = row);
        Entry = new LocalizationEntryViewModel();
        AddEntryCommand = new AsyncRelayCommand(
            AddEntryAsync,
            () => !_disposed,
            exception => Status = exception.Message
        );
        SaveEntryCommand = new RelayCommand(SaveEntry, CanChangeEntry);
        CommitEntryCommand = new RelayCommand(() =>
        {
            // The list is rebuilt by the edit, so the click that left the box has to land first.
            if (Typed() is { } row)
            {
                var value = Entry.Value;
                Dispatcher.UIThread.Post(() => Stage(row, value), DispatcherPriority.Background);
            }
        });
        SaveAndNextCommand = new RelayCommand(SaveAndNext, CanChangeEntry);
        RemoveEntryCommand = new RelayCommand(RemoveEntry, CanChangeEntry);
        RemoveLocaleCommand = new AsyncRelayCommand(
            RemoveLocaleAsync,
            () => CanChangeLocale,
            exception => Status = exception.Message
        );
        MakeFallbackCommand = new RelayCommand(MakeFallback, () => CanChangeLocale);
        _session.StateChanged += OnSessionStateChanged;
        Reload();
    }

    /// <summary>Removes the selected language after asking.</summary>
    public AsyncRelayCommand RemoveLocaleCommand { get; }

    /// <summary>Makes the selected language answer for the texts others lack.</summary>
    public RelayCommand MakeFallbackCommand { get; }

    /// <summary>The locales.</summary>
    public LocaleListViewModel Locales { get; }

    /// <summary>The key table.</summary>
    public KeyTableViewModel Keys { get; }

    /// <summary>The selected entry.</summary>
    public LocalizationEntryViewModel Entry { get; }

    /// <summary>Every key of the selected locale.</summary>
    public IReadOnlyList<LocalizationEntryRow> Entries
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>The selected locale code.</summary>
    public string SelectedLocale
    {
        get => _selectedLocale;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value.Trim() != _selectedLocale)
            {
                _selectedLocale = value.Trim();
                Refresh();
            }
        }
    }

    /// <summary>The selected locale of the list.</summary>
    public LocaleItem? SelectedLocaleItem
    {
        get => Locales.Find(_selectedLocale);
        set
        {
            // A list box reports no selection while its items change; that is not a choice of the author.
            if (value is not null)
            {
                SelectedLocale = value.Code;
            }
        }
    }

    /// <summary>The selected key row.</summary>
    public LocalizationEntryRow? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (SetProperty(ref _selectedEntry, value))
            {
                _selectedKey = value?.KeyText ?? string.Empty;
                ShowEntry();
            }
        }
    }

    /// <summary>The localization validation diagnostics of the draft.</summary>
    public override IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>The command that opens a dialog to stage a new entry.</summary>
    public AsyncRelayCommand AddEntryCommand { get; }

    /// <summary>The command that stages the selected entry's edited value.</summary>
    public RelayCommand SaveEntryCommand { get; }

    /// <summary>The command that stages a finished translation: the box was left.</summary>
    public RelayCommand CommitEntryCommand { get; }

    /// <summary>The command that stages the value and goes to the next missing key.</summary>
    public RelayCommand SaveAndNextCommand { get; }

    /// <summary>The command that removes the selected entry from the selected locale.</summary>
    public RelayCommand RemoveEntryCommand { get; }

    private async Task AddEntryAsync()
    {
        if (Dialogs is not { } dialogs)
        {
            Status = "The editor could not open the Add key dialog.";
            return;
        }

        var dialog = new AddLocalizationEntryDialog(ValidateNewKey)
        {
            Title = "Add localization key",
            PrimaryText = "Add",
        };
        if (await dialogs.ShowAsync(dialog).ConfigureAwait(true) is { } entry)
        {
            AddEntry(entry.Key, entry.Value);
        }
    }

    private string? ValidateNewKey(string keyText)
    {
        if (keyText.Length == 0)
        {
            return "Type a localization key before adding an entry.";
        }

        if (keyText.Any(char.IsWhiteSpace))
        {
            return "A key has no spaces. Join words with dots or hyphens, such as quest.old-well.name.";
        }

        var key = new LocalizationKey(keyText);
        return _draft.Localization.ContainsInLocale(key, _selectedLocale)
            ? $"The locale {_selectedLocale} already has {keyText}."
            : null;
    }

    /// <inheritdoc />
    public override bool Handles(DocumentPath path) => path.Kind == DocumentKind.Localization;

    /// <inheritdoc />
    public override void Reveal(DocumentPath path) => Select(path);

    /// <inheritdoc />
    public override string? NameOf(DocumentPath path) => path.Key.IsEmpty ? null : path.Key.Value;

    /// <inheritdoc />
    public override bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path) =>
        LocalizationValidator.TryResolve(diagnostic.Source, out path);

    /// <summary>Attaches a workspace session and loads the draft localization.</summary>
    /// <param name="session">The session to edit through.</param>
    public override void AttachSession(IProjectSession session)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_session, session))
        {
            Reload();
            return;
        }

        Detach();
        _session = session;
        _session.StateChanged += OnSessionStateChanged;
        Reload();
        Status = string.Empty;
    }

    /// <summary>Reveals the locale and key a document path addresses.</summary>
    /// <param name="path">The document path to reveal.</param>
    /// <returns><see langword="true"/> when the path addresses a localization entry.</returns>
    public bool Select(DocumentPath path)
    {
        if (path.Kind != DocumentKind.Localization)
        {
            return false;
        }

        _selectedLocale = string.IsNullOrWhiteSpace(path.Locale) ? _draft.Localization.FallbackLocale : path.Locale;
        _selectedKey = path.Key.IsEmpty ? string.Empty : path.Key.Value;
        Keys.Unfilter();
        Refresh();
        return true;
    }

    /// <summary>Stages a new entry for the selected locale; an existing key is left unchanged.</summary>
    public void AddEntry(string keyText, string value)
    {
        keyText = keyText.Trim();
        if (keyText.Length == 0)
        {
            Status = "Type a localization key before adding an entry.";
            return;
        }

        if (keyText.Any(char.IsWhiteSpace))
        {
            Status = "A key has no spaces. Join words with dots or hyphens, such as quest.old-well.name.";
            return;
        }

        var key = new LocalizationKey(keyText);
        if (_draft.Localization.ContainsInLocale(key, _selectedLocale))
        {
            Status =
                $"The locale {_selectedLocale} already has {keyText}. Select it in the list and save the entry to change it.";
            return;
        }

        var previous = _selectedKey;
        _selectedKey = keyText;
        if (!Apply(key, value))
        {
            _selectedKey = previous;
            return;
        }

        Status = $"Staged localization entry {_selectedLocale}/{keyText}.";
    }

    /// <summary>Stages the selected entry's edited value.</summary>
    public void SaveEntry()
    {
        if (SelectedEntry is not { } row)
        {
            Status = "Select a localization entry first.";
            return;
        }

        if (!row.HasValue && string.IsNullOrWhiteSpace(Entry.Value))
        {
            Status = $"Type a translation for {row.KeyText} first; an empty one would hide the fallback text.";
            return;
        }

        if (Apply(row.Key, Entry.Value))
        {
            Status = $"Staged localization update for {_selectedLocale}/{row.KeyText}.";
        }
    }

    /// <summary>Stages a translation that was typed and not yet staged, so that a save does not leave it out.</summary>
    public void CommitTyped()
    {
        if (Typed() is { } row)
        {
            Stage(row, Entry.Value);
        }
    }

    // The row whose box holds a translation worth staging: an empty one would hide the fallback text.
    private LocalizationEntryRow? Typed() =>
        SelectedEntry is { } row
        && Entry.Value != row.Value
        && (row.HasValue || !string.IsNullOrWhiteSpace(Entry.Value))
            ? row
            : null;

    private void Stage(LocalizationEntryRow row, string value)
    {
        if (Apply(row.Locale, row.Key, value))
        {
            Status = $"Staged localization update for {row.Locale}/{row.KeyText}.";
        }
    }

    /// <summary>Stages the value and selects the next missing key.</summary>
    public void SaveAndNext()
    {
        var key = _selectedKey;
        if (SelectedEntry is { } row && Entry.Value != row.Value)
        {
            SaveEntry();
        }

        if (Keys.NextMissing(key) is { } next)
        {
            SelectedEntry = next;
        }
    }

    /// <summary>Stages removal of the selected entry from the selected locale.</summary>
    public void RemoveEntry()
    {
        if (SelectedEntry is not { } row)
        {
            Status = "Select a localization entry first.";
            return;
        }

        if (!row.HasValue)
        {
            Status = $"The locale {_selectedLocale} does not define {row.KeyText}; nothing to remove.";
            return;
        }

        if (Apply(row.Key, null))
        {
            Status = $"Staged removal of localization entry {_selectedLocale}/{row.KeyText}.";
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            Detach();
            _disposed = true;
        }
    }

    private void Detach()
    {
        _session.StateChanged -= OnSessionStateChanged;
        _draft = ContentSnapshot.Empty;
        _selectedLocale = _draft.Localization.FallbackLocale;
        _selectedKey = string.Empty;
        Locales.Clear();
        Entry.Clear();
    }

    private bool OpenLocale(string code)
    {
        var existed = Locales.Find(code) is not null;
        if (!existed && !Stage([new AddLocaleEdit(code)]))
        {
            return false;
        }

        _selectedLocale = code;
        _selectedKey = string.Empty;
        Refresh();
        Status = existed ? $"{code} is already in the list, and is now selected." : $"Added {code}.";
        return true;
    }

    // The fallback language answers for the others, so it stays.
    private bool CanChangeLocale =>
        !_disposed
        && Locales.Find(_selectedLocale) is not null
        && _selectedLocale != _draft.Localization.FallbackLocale;

    private async Task RemoveLocaleAsync()
    {
        var code = _selectedLocale;
        var keys = _draft.Localization.Locales.TryGetValue(code, out var catalog)
            ? [.. catalog.Entries.Keys.Order()]
            : Array.Empty<LocalizationKey>();
        if (
            Dialogs is null
            || !await Dialogs
                .ConfirmAsync(
                    "Remove language",
                    FormattableString.Invariant(
                        $"Remove {code} and its {keys.Length} translations? Undo brings them back until you close the game folder."
                    )
                )
                .ConfigureAwait(true)
        )
        {
            return;
        }

        if (Stage([.. keys.Select(key => new SetLocalizationEdit(code, key, null)), new RemoveLocaleEdit(code)]))
        {
            Status = $"Removed {code}.";
        }
    }

    private void MakeFallback()
    {
        var code = _selectedLocale;
        if (!Stage([new SetFallbackLocaleEdit(code)]))
        {
            return;
        }

        var missing = Locales.Find(code)?.Missing ?? 0;
        Status =
            missing == 0
                ? $"{code} is now the fallback language."
                : FormattableString.Invariant(
                    $"{code} is now the fallback language. It lacks {missing} texts, which players would see as keys."
                );
    }

    private bool Stage(IReadOnlyList<WorkspaceEdit> edits)
    {
        try
        {
            _session.ApplyAll(edits);
            RaiseEditStaged();
            return true;
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
    }

    private bool CanChangeEntry() => !_disposed && SelectedEntry is not null;

    private bool Apply(LocalizationKey key, string? value) => Apply(_selectedLocale, key, value);

    private bool Apply(string locale, LocalizationKey key, string? value)
    {
        try
        {
            _session.Apply(new SetLocalizationEdit(locale, key, value));
            RaiseEditStaged();
            return true;
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        _draft = _session.TryGetDraftSnapshot(out var snapshot) ? snapshot : ContentSnapshot.Empty;
        Refresh();
        _diagnostics = LocalizationValidator.Diagnose(_draft.Localization);
        RaiseDiagnosticsChanged();
    }

    // Rebuilds the lists and keeps the selected key, or takes the first.
    private void Refresh()
    {
        Locales.Load(_draft.Localization);
        // A removed or undone language leaves the list.
        if (Locales.Find(_selectedLocale) is null)
        {
            _selectedLocale = _draft.Localization.FallbackLocale;
        }

        OnPropertyChanged(nameof(SelectedLocale));
        OnPropertyChanged(nameof(SelectedLocaleItem));
        Entries = LocalizationTable.Rows(_draft.Localization, _selectedLocale);
        Keys.Load(Entries, _selectedLocale);
        _selectedEntry = Entries.FirstOrDefault(row => row.KeyText == _selectedKey) ?? Entries.FirstOrDefault();
        _selectedKey = _selectedEntry?.KeyText ?? _selectedKey;
        OnPropertyChanged(nameof(SelectedEntry));
        ShowEntry();
    }

    private void ShowEntry()
    {
        Keys.Highlight(_selectedEntry);
        Entry.Show(_selectedEntry, _draft);
        SaveEntryCommand.RaiseCanExecuteChanged();
        SaveAndNextCommand.RaiseCanExecuteChanged();
        RemoveEntryCommand.RaiseCanExecuteChanged();
        AddEntryCommand.RaiseCanExecuteChanged();
        RemoveLocaleCommand.RaiseCanExecuteChanged();
        MakeFallbackCommand.RaiseCanExecuteChanged();
    }
}
