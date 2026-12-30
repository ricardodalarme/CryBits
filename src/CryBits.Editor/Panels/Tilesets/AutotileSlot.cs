using Avalonia.Media;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>One neighbour pattern of an autotile and the tile that draws it.</summary>
public sealed class AutotileSlot : ViewModelBase
{
    internal AutotileSlot(int index, byte mask, IImage? picture, Action<int> select)
    {
        Index = index;
        Mask = mask;
        Picture = picture;
        SelectCommand = new RelayCommand(() => select(index));
    }

    /// <summary>The slot number in the layout.</summary>
    public int Index { get; }

    /// <summary>The neighbours this pattern has.</summary>
    public byte Mask { get; }

    /// <summary>The picture of the tile in the slot.</summary>
    public IImage? Picture { get; }

    /// <summary>The automation name.</summary>
    public string Name => FormattableString.Invariant($"Pattern {Index + 1}");

    /// <summary>Makes the next atlas click fill this slot.</summary>
    public RelayCommand SelectCommand { get; }

    /// <summary>Whether the next atlas click fills this slot.</summary>
    public bool IsSelected
    {
        get;
        set => SetProperty(ref field, value);
    }
}
