using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Editors.ViewModels;
using System.Collections.ObjectModel;

namespace CryBits.Editors.Modules.Definitions;

/// <summary>One item of a shop, loot table or starting inventory, with up to three numbers.</summary>
public sealed class ItemRow : ViewModelBase
{
    private int _first;
    private int _second;
    private int _third;

    internal ItemRow(Action<ItemRow> remove)
    {
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    /// <summary>The item.</summary>
    public DefinitionReferencePicker<ItemDefinition> Item { get; } = new("Item");

    /// <summary>The buy price, drop chance per thousand or starting amount.</summary>
    public int First
    {
        get => _first;
        set => SetProperty(ref _first, value);
    }

    /// <summary>The sell price or the smallest drop.</summary>
    public int Second
    {
        get => _second;
        set => SetProperty(ref _second, value);
    }

    /// <summary>The largest drop.</summary>
    public int Third
    {
        get => _third;
        set => SetProperty(ref _third, value);
    }

    /// <summary>Removes this row.</summary>
    public RelayCommand RemoveCommand { get; }
}

/// <summary>An editable list of item rows.</summary>
public sealed class ItemRowList
{
    private readonly ObservableCollection<ItemRow> _rows = [];
    private readonly (int First, int Second, int Third) _defaults;
    private ContentSnapshot? _draft;

    /// <summary>Creates a list whose added rows start with these numbers.</summary>
    public ItemRowList(int first, int second = 0, int third = 0)
    {
        _defaults = (first, second, third);
        AddCommand = new RelayCommand(() => Add(null, _defaults.First, _defaults.Second, _defaults.Third));
    }

    /// <summary>The rows.</summary>
    public IReadOnlyList<ItemRow> Rows => _rows;

    /// <summary>Adds an empty row.</summary>
    public RelayCommand AddCommand { get; }

    /// <summary>Whether a row has no item chosen.</summary>
    public bool IsIncomplete => _rows.Any(static row => row.Item.SelectedId is null);

    /// <summary>Replaces the rows.</summary>
    public void Load(ContentSnapshot draft, IEnumerable<(ContentId<ItemDefinition> Item, int First, int Second, int Third)> rows)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(rows);
        _draft = draft;
        _rows.Clear();
        foreach (var row in rows)
        {
            Add(row.Item, row.First, row.Second, row.Third);
        }
    }

    private void Add(ContentId<ItemDefinition>? item, int first, int second, int third)
    {
        var row = new ItemRow(removed => _rows.Remove(removed)) { First = first, Second = second, Third = third };
        if (_draft is not null)
        {
            row.Item.Load(_draft.Definitions.Items, _draft.Localization);
            row.Item.Select(item);
        }

        _rows.Add(row);
    }
}
