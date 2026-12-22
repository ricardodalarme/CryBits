using CryBits.Content.Definitions;
using CryBits.Editor.ViewModels;
using System.Collections.ObjectModel;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>One attribute an equipped item changes.</summary>
public sealed class ModifierRow : ViewModelBase
{
    private AttributeKind _kind;
    private int _amount;

    internal ModifierRow(Action<ModifierRow> remove) => RemoveCommand = new RelayCommand(() => remove(this));

    /// <summary>The attributes to choose from.</summary>
    public IReadOnlyList<AttributeKind> Kinds { get; } = Enum.GetValues<AttributeKind>();

    /// <summary>The attribute.</summary>
    public AttributeKind Kind
    {
        get => _kind;
        set => SetProperty(ref _kind, value);
    }

    /// <summary>How much it changes by; negative lowers it.</summary>
    public int Amount
    {
        get => _amount;
        set => SetProperty(ref _amount, value);
    }

    /// <summary>Removes this row.</summary>
    public RelayCommand RemoveCommand { get; }
}

/// <summary>One thing using a potion does.</summary>
public sealed class EffectRow : ViewModelBase
{
    private VitalKind _vital;
    private int _amount;
    private int _durationTicks;

    internal EffectRow(Action<EffectRow> remove) => RemoveCommand = new RelayCommand(() => remove(this));

    /// <summary>The vitals to choose from.</summary>
    public IReadOnlyList<VitalKind> Vitals { get; } = Enum.GetValues<VitalKind>();

    /// <summary>Health or mana.</summary>
    public VitalKind Vital
    {
        get => _vital;
        set => SetProperty(ref _vital, value);
    }

    /// <summary>How much it restores; negative takes away.</summary>
    public int Amount
    {
        get => _amount;
        set => SetProperty(ref _amount, value);
    }

    /// <summary>How long it lasts; zero happens at once.</summary>
    public int DurationTicks
    {
        get => _durationTicks;
        set => SetProperty(ref _durationTicks, value);
    }

    /// <summary>Removes this row.</summary>
    public RelayCommand RemoveCommand { get; }
}

/// <summary>An editable list of rows.</summary>
public sealed class RowList<T>
{
    private readonly ObservableCollection<T> _rows = [];
    private readonly Func<Action<T>, T> _create;

    internal RowList(Func<Action<T>, T> create)
    {
        _create = create;
        AddCommand = new RelayCommand(() => Add());
    }

    /// <summary>The rows.</summary>
    public IReadOnlyList<T> Rows => _rows;

    /// <summary>Adds a row.</summary>
    public RelayCommand AddCommand { get; }

    /// <summary>Adds a row and returns it.</summary>
    public T Add()
    {
        var row = _create(removed => _rows.Remove(removed));
        _rows.Add(row);
        return row;
    }

    /// <summary>Removes every row.</summary>
    public void Clear() => _rows.Clear();
}
