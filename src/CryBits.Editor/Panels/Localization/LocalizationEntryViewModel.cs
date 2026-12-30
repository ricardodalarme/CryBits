using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Usage;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The selected key: its text in the locale, the fallback, and who shows it.</summary>
public sealed class LocalizationEntryViewModel : ViewModelBase, IUsageRows
{
    // Typed but unsaved text, with the stored value it was typed over (null when the locale had none).
    private readonly Dictionary<(string Locale, LocalizationKey Key), (string Text, string? Over)> _unsaved = [];
    private LocalizationEntryRow? _row;
    private string _value = string.Empty;

    internal LocalizationEntryViewModel() { }

    /// <summary>Whether a key is selected.</summary>
    public bool HasEntry => _row is not null;

    /// <summary>The selected key.</summary>
    public string KeyText => _row?.KeyText ?? "—";

    /// <summary>The label of the fallback text.</summary>
    public string SourceLabel
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Source";

    /// <summary>The fallback text.</summary>
    public string SourceText => _row?.FallbackValue ?? string.Empty;

    /// <summary>The label of the translation.</summary>
    public string ValueLabel => _row is null ? "Translation" : new LocaleItem(_row.Locale, 0).Name;

    /// <summary>The editable text of the selected key.</summary>
    public string Value
    {
        get => _value;
        set
        {
            if (!SetProperty(ref _value, value ?? string.Empty) || _row is not { } row)
            {
                return;
            }

            if (_value == row.Value)
            {
                _unsaved.Remove((row.Locale, row.Key));
            }
            else
            {
                _unsaved[(row.Locale, row.Key)] = (_value, Stored(row));
            }
        }
    }

    /// <summary>What the game shows for the key in this locale.</summary>
    public string PreviewText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The locale the preview comes from, or <c>missing</c>.</summary>
    public string PreviewSource
    {
        get;
        private set => SetProperty(ref field, value);
    } = "—";

    /// <summary>Why the preview shows that text.</summary>
    public string PreviewNote
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Whether the preview comes from the fallback locale.</summary>
    public bool PreviewUsesFallback
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Whether neither the locale nor the fallback has the key.</summary>
    public bool PreviewMissing
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Opens a document in the module that edits it.</summary>
    public Action<DocumentPath>? OpenDocument { get; set; }

    /// <summary>The documents that show the key.</summary>
    public IReadOnlyList<UsageRow> Rows
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    internal void Clear()
    {
        _unsaved.Clear();
        Show(null, ContentSnapshot.Empty);
    }

    internal void Show(LocalizationEntryRow? row, ContentSnapshot draft)
    {
        _row = row;
        _value = TextFor(row);
        SourceLabel = $"Source ({draft.Localization.FallbackLocale})";
        Preview(row, draft.Localization.FallbackLocale);
        Rows = row is null
            ? []
            : [.. ContentReferences.UsesOfLocalizationKey(draft, row.Key).Select(use => Link(draft, use))];
        OnPropertyChanged(nameof(HasEntry));
        OnPropertyChanged(nameof(KeyText));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(ValueLabel));
        OnPropertyChanged(nameof(Value));
    }

    private UsageRow Link(ContentSnapshot draft, ReferenceUsage use)
    {
        var id = Guid.Parse(use.Id);
        var type = ContentType.Find(
            use.Kind,
            draft.Definitions.ModuleCatalogs.Select(static catalog => ContentType.Of(catalog.DefinitionType))
        );
        var path = type is null ? DocumentPath.Map(new MapId(id)) : DocumentPath.Definition(type, id);
        var name = type is null ? DefinitionNames.FindMap(draft, id) : DefinitionNames.Find(draft, type, id);
        return new UsageRow(name ?? use.Source, use.Kind, new RelayCommand(() => OpenDocument?.Invoke(path)));
    }

    private void Preview(LocalizationEntryRow? row, string fallback)
    {
        PreviewUsesFallback = row is { HasValue: false, HasFallback: true };
        PreviewMissing = row is { HasValue: false, HasFallback: false };
        PreviewText =
            row is null ? string.Empty
            : PreviewMissing ? row.KeyText
            : row.DisplayValue;
        PreviewSource =
            row is null ? "—"
            : PreviewMissing ? "missing"
            : PreviewUsesFallback ? fallback
            : row.Locale;
        PreviewNote =
            row is null ? string.Empty
            : PreviewMissing && row.Locale == fallback ? $"{fallback} has no value, so the game shows the key."
            : PreviewMissing ? $"Neither {row.Locale} nor {fallback} has a value, so the game shows the key."
            : PreviewUsesFallback ? $"Resolves from {fallback}: {row.Locale} has no value."
            : $"Resolves from {row.Locale}.";
    }

    // Unsaved text survives until the stored value under it changes, such as by saving or undo.
    private string TextFor(LocalizationEntryRow? row)
    {
        if (row is null)
        {
            return string.Empty;
        }

        if (_unsaved.TryGetValue((row.Locale, row.Key), out var unsaved))
        {
            if (unsaved.Over == Stored(row))
            {
                return unsaved.Text;
            }

            _unsaved.Remove((row.Locale, row.Key));
        }

        return row.Value;
    }

    private static string? Stored(LocalizationEntryRow row) => row.HasValue ? row.Value : null;
}
