using System.Collections.ObjectModel;
using CryBits.Content.Localization;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The locales of the game and the checks of the selected one.</summary>
public sealed class LocaleListViewModel : ViewModelBase
{
    private readonly ObservableCollection<LocaleItem> _items = [];
    private readonly Func<string, bool> _open;
    private readonly Func<IEditorDialogs?> _dialogs;

    internal LocaleListViewModel(Func<string, bool> open, Func<IEditorDialogs?> dialogs)
    {
        _open = open;
        _dialogs = dialogs;
        AddCommand = new AsyncRelayCommand(AddAsync, onFault: exception => Error = exception.Message);
    }

    /// <summary>The locales.</summary>
    public IReadOnlyList<LocaleItem> Items => _items;

    /// <summary>The locale codes.</summary>
    public IReadOnlyList<string> Codes => [.. _items.Select(static item => item.Code)];

    /// <summary>The locale that answers for a missing key.</summary>
    public string Fallback
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Why a typed code was refused, or empty.</summary>
    public string Error
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Opens a dialog to add or select a locale table.</summary>
    public AsyncRelayCommand AddCommand { get; }

    /// <summary>Opens or selects a locale table.</summary>
    /// <param name="text">The locale code.</param>
    /// <returns><see langword="true"/> when the locale was opened.</returns>
    public bool Add(string text)
    {
        if (!LocaleCodes.TryCanonicalize(text.Trim(), out var code))
        {
            Error = "Type a locale code such as en or pt-BR: letters and digits, with parts separated by '-'.";
            return false;
        }

        Error = string.Empty;
        // An existing table wins over a second spelling of the same code.
        var existing = _items.FirstOrDefault(item =>
            string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase)
        );
        return _open(existing?.Code ?? code);
    }

    private async Task AddAsync()
    {
        if (_dialogs() is not { } dialogs)
        {
            Error = "The editor could not open the Add language dialog.";
            return;
        }

        var dialog = new TextPromptDialog(ValidateCode)
        {
            Title = "Add language",
            PrimaryText = "Add",
            Label = "Code",
            AutomationName = "New locale code",
            Placeholder = "Code, such as fr",
        };
        if (await dialogs.ShowAsync(dialog).ConfigureAwait(true) is { } code)
        {
            Add(code);
        }
    }

    internal void Clear() => _items.Clear();

    internal LocaleItem? Find(string code) => _items.FirstOrDefault(item => item.Code == code);

    internal void Load(LocalizationSet set)
    {
        Fallback = set.FallbackLocale;
        var codes = new SortedSet<string>(set.SortedLocales, StringComparer.Ordinal) { set.FallbackLocale };
        var keys = LocalizationTable.Keys(set);

        // Changed in place: clearing would drop the list box selection, and this can run while the list box
        // is still reporting one.
        for (var index = _items.Count - 1; index >= 0; index--)
        {
            if (!codes.Contains(_items[index].Code))
            {
                _items.RemoveAt(index);
            }
        }

        var position = 0;
        foreach (var code in codes)
        {
            var item = new LocaleItem(code, keys.Count(key => !set.ContainsInLocale(key, code)))
            {
                IsFallback = code == set.FallbackLocale,
            };
            if (position == _items.Count || _items[position].Code != code)
            {
                _items.Insert(position, item);
            }
            else if (_items[position] != item)
            {
                _items[position] = item;
            }

            position++;
        }
    }

    private static string? ValidateCode(string code) =>
        LocaleCodes.TryCanonicalize(code, out _)
            ? null
            : "Type a locale code such as en or pt-BR: letters and digits, with parts separated by '-'.";
}
