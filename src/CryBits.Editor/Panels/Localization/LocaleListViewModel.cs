using System.Collections.ObjectModel;
using CryBits.Content.Localization;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The locales of the game and the checks of the selected one.</summary>
public sealed class LocaleListViewModel : ViewModelBase
{
    // A new table has no entry yet, so the draft does not know it. It stays listed until the session ends.
    private readonly SortedSet<string> _opened = [with(StringComparer.Ordinal)];
    private readonly ObservableCollection<LocaleItem> _items = [];
    private readonly Func<string, bool> _open;

    internal LocaleListViewModel(Func<string, bool> open)
    {
        _open = open;
        AddCommand = new RelayCommand(Add);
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

    /// <summary>The locale code typed for a new table.</summary>
    public string NewCode
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Why a typed code was refused, or empty.</summary>
    public string Error
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Opens or selects the locale table typed in <see cref="NewCode"/>.</summary>
    public RelayCommand AddCommand { get; }

    /// <summary>Opens or selects the locale table typed in <see cref="NewCode"/>.</summary>
    public void Add()
    {
        if (!LocaleCodes.TryCanonicalize(NewCode.Trim(), out var code))
        {
            Error = "Type a locale code such as en or pt-BR: letters and digits, with parts separated by '-'.";
            return;
        }

        Error = string.Empty;
        // An existing table wins over a second spelling of the same code.
        var existing = _items.FirstOrDefault(item =>
            string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase)
        );
        if (_open(existing?.Code ?? code))
        {
            NewCode = string.Empty;
        }
    }

    internal void Clear()
    {
        _opened.Clear();
        _items.Clear();
    }

    internal LocaleItem? Find(string code) => _items.FirstOrDefault(item => item.Code == code);

    internal void Load(LocalizationSet set, string selected)
    {
        Fallback = set.FallbackLocale;
        _opened.Add(selected);
        var codes = new SortedSet<string>(set.SortedLocales, StringComparer.Ordinal) { set.FallbackLocale };
        codes.UnionWith(_opened);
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
            var item = new LocaleItem(code, keys.Count(key => !set.ContainsInLocale(key, code)));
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
}
