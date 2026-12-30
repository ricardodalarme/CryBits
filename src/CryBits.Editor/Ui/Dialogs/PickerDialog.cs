namespace CryBits.Editor.Ui.Dialogs;

/// <summary>One thing to pick: its name, what it is and its picture.</summary>
/// <param name="Id">The identity the caller gets back.</param>
/// <param name="Name">What the author reads and searches.</param>
/// <param name="Detail">A short kind or folder, shown at the right.</param>
/// <param name="ThumbnailPath">The picture file, or <see langword="null"/>.</param>
public sealed record PickerItem(string Id, string Name, string Detail = "", string? ThumbnailPath = null);

/// <summary>A searchable choice among many entries or pictures.</summary>
public abstract class PickerDialog : EditorDialog<PickerItem?>
{
    private readonly IReadOnlyList<PickerItem> _all;

    /// <summary>Creates the dialog.</summary>
    /// <param name="items">Everything on offer.</param>
    /// <param name="selected">The identity chosen now.</param>
    protected PickerDialog(IReadOnlyList<PickerItem> items, string? selected)
    {
        _all = items;
        Items = items;
        Selected = items.FirstOrDefault(item => item.Id == selected) ?? (items.Count > 0 ? items[0] : null);
    }

    /// <summary>The entries that match <see cref="Search"/>.</summary>
    public IReadOnlyList<PickerItem> Items
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The highlighted entry.</summary>
    public PickerItem? Selected
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    }

    /// <summary>Narrows the list by name.</summary>
    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Items = [.. _all.Where(item => item.Name.Contains(field, StringComparison.OrdinalIgnoreCase))];
                Selected = Items.Count > 0 ? Items[0] : null;
            }
        }
    } = string.Empty;

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Selected is not null;

    /// <inheritdoc />
    public override PickerItem? Cancelled => null;

    /// <inheritdoc />
    public override PickerItem? Accepted => Selected;
}

/// <summary>Pick a definition, such as an item.</summary>
public sealed class EntityPickerDialog(IReadOnlyList<PickerItem> items, string? selected)
    : PickerDialog(items, selected);

/// <summary>Pick an image or sound from a grid of pictures.</summary>
public sealed class AssetPickerDialog(IReadOnlyList<PickerItem> items, string? selected)
    : PickerDialog(items, selected);
