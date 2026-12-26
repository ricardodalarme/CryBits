using CryBits.Content.Pipeline.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace CryBits.Editor.Panels.Localization;

/// <summary>One key row in the selected locale table.</summary>
/// <param name="Key">The localization key.</param>
/// <param name="Locale">The selected locale.</param>
/// <param name="HasValue">Whether the selected locale defines the key.</param>
/// <param name="Value">The value in the selected locale, or empty when absent.</param>
/// <param name="HasFallback">Whether the fallback locale defines the key.</param>
/// <param name="FallbackValue">The fallback-locale value, or empty when absent.</param>
public sealed record LocalizationEntryRow(
    LocalizationKey Key,
    string Locale,
    bool HasValue,
    string Value,
    bool HasFallback,
    string FallbackValue)
{
    /// <summary>The key text.</summary>
    public string KeyText => Key.Value;

    /// <summary>The value in the selected locale, or a note when the row is a gap.</summary>
    public string DisplayValue => HasValue
        ? Value
        : HasFallback
            ? FormattableString.Invariant($"(fallback) {FallbackValue}")
            : "(missing)";

    /// <summary>Whether the selected locale is missing this key.</summary>
    public bool IsMissing => !HasValue;

    /// <inheritdoc />
    public override string ToString() => KeyText;
}

/// <summary>
/// The Localization module: per-locale tables, typed entry edits, completeness/placeholder validation, and
/// fallback-locale preview.
/// </summary>
/// <remarks>
/// <para>
/// Every add, update, and remove is a typed <see cref="SetLocalizationEdit"/> applied through
/// <see cref="IProjectSession"/>, so undo/redo and the publish replay carry localization changes
/// alongside every other workspace document.
/// </para>
/// <para>
/// Validation reports missing keys (a key only in another locale, or a fallback key a locale has not
/// translated) and <c>{0}</c>/<c>{name}</c> placeholder mismatches against the fallback locale. Diagnostics
/// use <c>localization/{locale}/{key}</c> sources so the shell can navigate to the exact locale and key.
/// Empty-text warnings stay with <c>ContentValidator</c> and reach the same panel through the workspace
/// validation pass.
/// </para>
/// </remarks>
public sealed class LocalizationEditorViewModel : EditorModuleViewModel, IDisposable
{
    private readonly ObservableCollection<string> _locales = [];

    // A new table has no entry yet, so the draft does not know it. It stays listed until the session ends.
    private readonly SortedSet<string> _openedLocales = new(StringComparer.Ordinal);
    private readonly ObservableCollection<LocalizationEntryRow> _entries = [];

    // Typed but unsaved text, with the stored value it was typed over (null when the locale had none).
    private readonly Dictionary<(string Locale, LocalizationKey Key), (string Text, string? Over)> _unsaved = [];
    private IProjectSession? _session;
    private ContentSnapshot _draft = ContentSnapshot.Empty;
    private LocalizationSet _set = LocalizationSet.Empty;
    private string _selectedLocale = "en";
    private string _selectedKey = string.Empty;
    private LocalizationEntryRow? _selectedEntry;
    private string _entryValue = string.Empty;
    private string _newLocaleCode = string.Empty;
    private string _newKey = string.Empty;
    private string _newValue = string.Empty;
    private string _previewKey = string.Empty;
    private string _previewText = string.Empty;
    private string _previewSource = "—";
    private bool _previewUsesFallback;
    private bool _previewMissing;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;

    /// <summary>Creates the Localization module.</summary>
    public LocalizationEditorViewModel()
        : base(
            "localization",
            "Localization",
            "Edit locale tables, validate missing keys and placeholders, and preview fallback resolution.")
    {
        AddLocaleCommand = new RelayCommand(AddLocale, () => !_disposed);
        AddEntryCommand = new RelayCommand(AddEntry, () => !_disposed && _session is not null);
        SaveEntryCommand = new RelayCommand(SaveEntry, () => !_disposed && _session is not null && SelectedEntry is not null);
        RemoveEntryCommand = new RelayCommand(RemoveEntry, () => !_disposed && _session is not null && SelectedEntry is not null);

        RebuildLocales();
        RebuildEntries(string.Empty);
        RefreshValidation();
    }

    /// <summary>Raised when the module's validation diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>Raised after the module staged a typed edit, so the shell can start validation.</summary>
    public event EventHandler? EditStaged;

    /// <summary>The locale codes offered by the table selector.</summary>
    public IReadOnlyList<string> Locales => _locales;

    /// <summary>The keys of the selected locale table.</summary>
    public IReadOnlyList<LocalizationEntryRow> Entries => _entries;

    /// <summary>The fallback locale of the draft.</summary>
    public string FallbackLocale => _set.FallbackLocale;

    /// <summary>The selected locale code.</summary>
    public string SelectedLocale
    {
        get => _selectedLocale;
        set
        {
            // A list box reports no selection while its items change; that is not a choice of the author.
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var next = value.Trim();
            if (string.Equals(_selectedLocale, next, StringComparison.Ordinal))
            {
                return;
            }

            _selectedLocale = next;
            RebuildLocales();
            OnPropertyChanged(nameof(SelectedLocale));
            RebuildEntries(_selectedKey);
            RefreshPreview();
            RaiseCommandStates();
        }
    }

    /// <summary>The selected key row.</summary>
    public LocalizationEntryRow? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (!SetProperty(ref _selectedEntry, value))
            {
                return;
            }

            _selectedKey = value?.Key.Value ?? string.Empty;
            _entryValue = TextFor(value);
            _previewKey = value?.Key.Value ?? _previewKey;
            OnPropertyChanged(nameof(SelectedKeyText));
            OnPropertyChanged(nameof(EntryValue));
            OnPropertyChanged(nameof(PreviewKey));
            RefreshPreview();
            RaiseCommandStates();
        }
    }

    /// <summary>The key text of the selected row, or a dash when nothing is selected.</summary>
    public string SelectedKeyText => _selectedEntry?.Key.Value ?? "—";

    /// <summary>The editable value of the selected key.</summary>
    public string EntryValue
    {
        get => _entryValue;
        set
        {
            if (!SetProperty(ref _entryValue, value ?? string.Empty) || _selectedEntry is not { } row)
            {
                return;
            }

            if (string.Equals(_entryValue, row.Value, StringComparison.Ordinal))
            {
                _unsaved.Remove((row.Locale, row.Key));
            }
            else
            {
                _unsaved[(row.Locale, row.Key)] = (_entryValue, StoredValue(row));
            }
        }
    }

    /// <summary>The locale code typed for a new table.</summary>
    public string NewLocaleCode
    {
        get => _newLocaleCode;
        set => SetProperty(ref _newLocaleCode, value ?? string.Empty);
    }

    /// <summary>The key typed in the new-entry form.</summary>
    public string NewKey
    {
        get => _newKey;
        set => SetProperty(ref _newKey, value ?? string.Empty);
    }

    /// <summary>The value typed in the new-entry form.</summary>
    public string NewValue
    {
        get => _newValue;
        set => SetProperty(ref _newValue, value ?? string.Empty);
    }

    /// <summary>The key shown by the fallback preview.</summary>
    public string PreviewKey
    {
        get => _previewKey;
        set
        {
            if (SetProperty(ref _previewKey, value ?? string.Empty))
            {
                RefreshPreview();
            }
        }
    }

    /// <summary>The resolved fallback preview text.</summary>
    public string PreviewText
    {
        get => _previewText;
        private set => SetProperty(ref _previewText, value);
    }

    /// <summary>The locale the preview resolved from, or <c>missing</c>.</summary>
    public string PreviewSource
    {
        get => _previewSource;
        private set => SetProperty(ref _previewSource, value);
    }

    /// <summary>Whether the preview resolved from the fallback locale.</summary>
    public bool PreviewUsesFallback
    {
        get => _previewUsesFallback;
        private set => SetProperty(ref _previewUsesFallback, value);
    }

    /// <summary>Whether neither the selected locale nor the fallback locale defines the preview key.</summary>
    public bool PreviewMissing
    {
        get => _previewMissing;
        private set => SetProperty(ref _previewMissing, value);
    }

    /// <summary>The localization validation diagnostics of the draft.</summary>
    public IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>The command that opens or selects a locale table.</summary>
    public RelayCommand AddLocaleCommand { get; }

    /// <summary>The command that stages a new entry.</summary>
    public RelayCommand AddEntryCommand { get; }

    /// <summary>The command that stages the selected entry's edited value.</summary>
    public RelayCommand SaveEntryCommand { get; }

    /// <summary>The command that removes the selected entry from the selected locale.</summary>
    public RelayCommand RemoveEntryCommand { get; }

    /// <summary>Attaches a workspace session and loads the draft localization.</summary>
    /// <param name="session">The session to edit through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public void AttachSession(IProjectSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (ReferenceEquals(_session, session))
        {
            ReloadFromSession();
            return;
        }

        DetachSession();
        _session = session;
        _session.StateChanged += OnSessionStateChanged;
        ReloadFromSession();
        Status = "Localization tables loaded from the draft.";
    }

    /// <summary>Detaches the current session, if any.</summary>
    public void DetachSession()
    {
        if (_session is not null)
        {
            _session.StateChanged -= OnSessionStateChanged;
            _session = null;
        }

        _draft = ContentSnapshot.Empty;
        _set = LocalizationSet.Empty;
        _selectedLocale = _set.FallbackLocale;
        _selectedKey = string.Empty;
        _previewKey = string.Empty;
        _openedLocales.Clear();
        _unsaved.Clear();
        RebuildLocales();
        RebuildEntries(string.Empty);
        RefreshPreview();
        RefreshValidation();
        OnPropertyChanged(nameof(FallbackLocale));
        RaiseCommandStates();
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

        _selectedLocale = string.IsNullOrWhiteSpace(path.Locale) ? _set.FallbackLocale : path.Locale;
        _selectedKey = path.Key.IsEmpty ? string.Empty : path.Key.Value;
        RebuildLocales();
        OnPropertyChanged(nameof(SelectedLocale));
        RebuildEntries(_selectedKey);
        RefreshPreview();
        Status = FormattableString.Invariant(
            $"Editing localization {_selectedLocale}/{_selectedKey}.");
        return true;
    }

    /// <summary>Resolves a localization diagnostic source to the locale and key document path.</summary>
    /// <param name="diagnostic">The diagnostic to resolve.</param>
    /// <param name="path">The resolved document path.</param>
    /// <returns><see langword="true"/> when the source names a localization entry.</returns>
    public bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path)
    {
        string? source = diagnostic.Source;
        if (string.IsNullOrWhiteSpace(source))
        {
            path = default;
            return false;
        }

        const string prefix = "localization/";
        if (source.StartsWith(prefix, StringComparison.Ordinal))
        {
            string remainder = source[prefix.Length..];
            int slash = remainder.IndexOf('/', StringComparison.Ordinal);
            if (slash > 0 && slash < remainder.Length - 1)
            {
                string locale = remainder[..slash];
                string key = remainder[(slash + 1)..];
                path = DocumentPath.Localization(locale, new LocalizationKey(key));
                return true;
            }
        }

        path = default;
        return false;
    }

    /// <summary>Opens or selects the locale table typed in <see cref="NewLocaleCode"/>.</summary>
    public void AddLocale()
    {
        if (!LocaleCodes.TryCanonicalize(NewLocaleCode.Trim(), out string code))
        {
            Status = "Type a locale code such as en or pt-BR: letters and digits, with parts separated by '-'.";
            return;
        }

        // An existing table wins over a second spelling of the same code.
        string locale = _locales.FirstOrDefault(
            existing => string.Equals(existing, code, StringComparison.OrdinalIgnoreCase)) ?? code;
        _selectedLocale = locale;
        _selectedKey = string.Empty;
        NewLocaleCode = string.Empty;
        RebuildLocales();
        OnPropertyChanged(nameof(SelectedLocale));
        RebuildEntries(string.Empty);
        RefreshPreview();
        Status = FormattableString.Invariant(
            $"Locale table {locale} selected. Add an entry to stage it in the workspace.");
    }

    /// <summary>Stages a new entry for the selected locale; an existing key is left unchanged.</summary>
    public void AddEntry()
    {
        var keyText = NewKey.Trim();
        if (keyText.Length == 0)
        {
            Status = "Type a localization key before adding an entry.";
            return;
        }

        if (_session is null)
        {
            Status = "Open a workspace before editing localization.";
            return;
        }

        var locale = string.IsNullOrWhiteSpace(_selectedLocale) ? _set.FallbackLocale : _selectedLocale;
        var key = new LocalizationKey(keyText);
        if (_set.ContainsInLocale(key, locale))
        {
            Status = FormattableString.Invariant(
                $"The locale {locale} already has {keyText}. Select it in the list and use Save entry to change it.");
            return;
        }

        _selectedLocale = locale;
        _selectedKey = keyText;
        string value = NewValue ?? string.Empty;
        if (!ApplyEdit(new SetLocalizationEdit(locale, key, value)))
        {
            return;
        }

        NewKey = string.Empty;
        NewValue = string.Empty;
        Status = FormattableString.Invariant($"Staged localization entry {locale}/{keyText}.");
    }

    /// <summary>Stages the selected entry's edited value.</summary>
    public void SaveEntry()
    {
        if (_session is null)
        {
            Status = "Open a workspace before editing localization.";
            return;
        }

        if (SelectedEntry is not { } row)
        {
            Status = "Select a localization entry first.";
            return;
        }

        var locale = string.IsNullOrWhiteSpace(_selectedLocale) ? _set.FallbackLocale : _selectedLocale;
        if (!row.HasValue && string.IsNullOrWhiteSpace(EntryValue))
        {
            Status = FormattableString.Invariant(
                $"Type a translation for {row.Key.Value} first; an empty one would hide the fallback text.");
            return;
        }

        _selectedKey = row.Key.Value;
        if (!ApplyEdit(new SetLocalizationEdit(locale, row.Key, EntryValue ?? string.Empty)))
        {
            return;
        }

        Status = FormattableString.Invariant($"Staged localization update for {locale}/{row.Key.Value}.");
    }

    /// <summary>Stages removal of the selected entry from the selected locale.</summary>
    public void RemoveEntry()
    {
        if (_session is null)
        {
            Status = "Open a workspace before editing localization.";
            return;
        }

        if (SelectedEntry is not { } row)
        {
            Status = "Select a localization entry first.";
            return;
        }

        var locale = string.IsNullOrWhiteSpace(_selectedLocale) ? _set.FallbackLocale : _selectedLocale;
        if (!_set.ContainsInLocale(row.Key, locale))
        {
            Status = FormattableString.Invariant(
                $"The locale {locale} does not define {row.Key.Value}; nothing to remove.");
            return;
        }

        _selectedKey = row.Key.Value;
        if (!ApplyEdit(new SetLocalizationEdit(locale, row.Key, null)))
        {
            return;
        }

        Status = FormattableString.Invariant($"Staged removal of localization entry {locale}/{row.Key.Value}.");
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
    }

    private static string? StoredValue(LocalizationEntryRow row) => row.HasValue ? row.Value : null;

    // Unsaved text survives until the stored value under it changes, such as by saving or undo.
    private string TextFor(LocalizationEntryRow? row)
    {
        if (row is null)
        {
            return string.Empty;
        }

        if (_unsaved.TryGetValue((row.Locale, row.Key), out var unsaved))
        {
            if (string.Equals(unsaved.Over, StoredValue(row), StringComparison.Ordinal))
            {
                return unsaved.Text;
            }

            _unsaved.Remove((row.Locale, row.Key));
        }

        return row.Value;
    }

    private bool ApplyEdit(WorkspaceEdit edit)
    {
        try
        {
            _session!.Apply(edit);
            EditStaged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => ReloadFromSession();

    private void ReloadFromSession()
    {
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot)
            ? snapshot
            : ContentSnapshot.Empty;
        _set = _draft.Localization;
        if (string.IsNullOrWhiteSpace(_selectedLocale))
        {
            _selectedLocale = _set.FallbackLocale;
        }

        RebuildLocales();
        OnPropertyChanged(nameof(FallbackLocale));
        OnPropertyChanged(nameof(SelectedLocale));
        RebuildEntries(_selectedKey);
        RefreshPreview();
        RefreshValidation();
    }

    private void RebuildLocales()
    {
        var locales = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string locale in _set.SortedLocales)
        {
            locales.Add(locale);
        }

        locales.Add(_set.FallbackLocale);
        if (!string.IsNullOrWhiteSpace(_selectedLocale))
        {
            _openedLocales.Add(_selectedLocale);
        }

        locales.UnionWith(_openedLocales);

        // Changed in place: clearing would drop the list box selection, and this can run while the list box
        // is still reporting one.
        for (var index = _locales.Count - 1; index >= 0; index--)
        {
            if (!locales.Contains(_locales[index]))
            {
                _locales.RemoveAt(index);
            }
        }

        var position = 0;
        foreach (string locale in locales)
        {
            if (position == _locales.Count || !string.Equals(_locales[position], locale, StringComparison.Ordinal))
            {
                _locales.Insert(position, locale);
            }

            position++;
        }

        OnPropertyChanged(nameof(Locales));
    }

    private void RebuildEntries(string selectedKey)
    {
        var keys = new SortedSet<LocalizationKey>();
        foreach (string locale in _set.SortedLocales)
        {
            foreach (LocalizationKey key in _set.Locales[locale].SortedKeys)
            {
                keys.Add(key);
            }
        }

        string localeCode = string.IsNullOrWhiteSpace(_selectedLocale) ? _set.FallbackLocale : _selectedLocale;
        _set.Locales.TryGetValue(localeCode, out LocalizationCatalog? selectedCatalog);
        _set.Locales.TryGetValue(_set.FallbackLocale, out LocalizationCatalog? fallbackCatalog);

        _entries.Clear();
        foreach (LocalizationKey key in keys)
        {
            var hasValue = selectedCatalog is not null && selectedCatalog.TryGet(key, out _);
            string value = hasValue ? selectedCatalog!.Get(key) : string.Empty;
            var hasFallback = fallbackCatalog is not null && fallbackCatalog.TryGet(key, out _);
            string fallbackValue = hasFallback ? fallbackCatalog!.Get(key) : string.Empty;
            _entries.Add(new LocalizationEntryRow(
                key,
                localeCode,
                hasValue,
                value,
                hasFallback,
                fallbackValue));
        }

        LocalizationEntryRow? match =
            _entries.FirstOrDefault(row => string.Equals(row.Key.Value, selectedKey, StringComparison.Ordinal))
            ?? _entries.FirstOrDefault();
        _selectedEntry = match;
        if (match is not null)
        {
            _selectedKey = match.Key.Value;
            _entryValue = TextFor(match);
            _previewKey = match.Key.Value;
        }
        else
        {
            _entryValue = string.Empty;
        }

        OnPropertyChanged(nameof(Entries));
        OnPropertyChanged(nameof(SelectedEntry));
        OnPropertyChanged(nameof(SelectedKeyText));
        OnPropertyChanged(nameof(EntryValue));
        OnPropertyChanged(nameof(PreviewKey));
        RaiseCommandStates();
    }

    private void RefreshPreview()
    {
        if (string.IsNullOrWhiteSpace(_previewKey))
        {
            PreviewText = string.Empty;
            PreviewSource = "—";
            PreviewUsesFallback = false;
            PreviewMissing = false;
            return;
        }

        var key = new LocalizationKey(_previewKey);
        string locale = string.IsNullOrWhiteSpace(_selectedLocale) ? _set.FallbackLocale : _selectedLocale;
        if (_set.ContainsInLocale(key, locale))
        {
            PreviewText = _set.Locales[locale].Get(key);
            PreviewSource = locale;
            PreviewUsesFallback = false;
            PreviewMissing = false;
            return;
        }

        if (!string.Equals(locale, _set.FallbackLocale, StringComparison.Ordinal) &&
            _set.ContainsInLocale(key, _set.FallbackLocale))
        {
            PreviewText = _set.Locales[_set.FallbackLocale].Get(key);
            PreviewSource = _set.FallbackLocale;
            PreviewUsesFallback = true;
            PreviewMissing = false;
            return;
        }

        PreviewText = key.Value;
        PreviewSource = "missing";
        PreviewUsesFallback = false;
        PreviewMissing = true;
    }

    private void RefreshValidation()
    {
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        string fallback = _set.FallbackLocale;
        var keys = new SortedSet<LocalizationKey>();
        foreach (string locale in _set.SortedLocales)
        {
            foreach (LocalizationKey key in _set.Locales[locale].SortedKeys)
            {
                keys.Add(key);
            }
        }

        foreach (LocalizationKey key in keys)
        {
            if (!_set.ContainsInLocale(key, fallback))
            {
                diagnostics.Add(new Diagnostic(
                    LocalizationDiagnosticCodes.MissingFallbackKey,
                    DiagnosticSeverity.Error,
                    FormattableString.Invariant(
                        $"The fallback locale '{fallback}' does not define the key '{key.Value}'."),
                    Source(fallback, key)));
                continue;
            }

            string fallbackText = _set.Locales[fallback].Get(key);
            foreach (string locale in _set.SortedLocales)
            {
                if (string.Equals(locale, fallback, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!_set.ContainsInLocale(key, locale))
                {
                    diagnostics.Add(new Diagnostic(
                        LocalizationDiagnosticCodes.MissingTranslation,
                        DiagnosticSeverity.Warning,
                        FormattableString.Invariant(
                            $"The locale '{locale}' does not translate the key '{key.Value}'."),
                        Source(locale, key)));
                    continue;
                }

                string translation = _set.Locales[locale].Get(key);
                if (!LocalizationPlaceholders.Mismatch(fallbackText, translation, out var missing, out var extra))
                {
                    continue;
                }

                var differences = new List<string>(2);
                if (!missing.IsDefaultOrEmpty)
                {
                    differences.Add("missing " + string.Join(", ", missing));
                }

                if (!extra.IsDefaultOrEmpty)
                {
                    differences.Add("unexpected " + string.Join(", ", extra));
                }

                diagnostics.Add(new Diagnostic(
                    LocalizationDiagnosticCodes.PlaceholderMismatch,
                    DiagnosticSeverity.Error,
                    FormattableString.Invariant(
                        $"The translation for '{key.Value}' in '{locale}' differs from '{fallback}' placeholders: {string.Join("; ", differences)}."),
                    Source(locale, key)));
            }
        }

        _diagnostics = diagnostics.ToImmutable();
        OnPropertyChanged(nameof(EditorDiagnostics));
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseCommandStates()
    {
        AddEntryCommand.RaiseCanExecuteChanged();
        SaveEntryCommand.RaiseCanExecuteChanged();
        RemoveEntryCommand.RaiseCanExecuteChanged();
    }

    private static string Source(string locale, LocalizationKey key) =>
        FormattableString.Invariant($"localization/{locale}/{key.Value}");
}
