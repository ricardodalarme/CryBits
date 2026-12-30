using CryBits.Editor.Panels.Definitions.Fields;

namespace CryBits.Editor.Panels.Definitions.Screen;

/// <summary>A titled group of fields.</summary>
internal sealed class FormSectionViewModel : ViewModelBase
{
    public FormSectionViewModel(string title, IReadOnlyList<FieldViewModel> fields)
    {
        Title = title;
        Fields = fields;
        // A list alone under a header needs no label of its own.
        if (fields is [ListFieldViewModel list])
        {
            list.IsBare = true;
        }

        // Labels do not wrap, so the column grows with the longest one.
        var width = Math.Clamp(
            fields.Select(static item => item.Label.Length).DefaultIfEmpty().Max() * 7.5 + 8,
            100,
            200
        );
        foreach (var field in fields)
        {
            field.SectionLabelWidth = width;
        }
    }

    public string Title { get; }

    /// <summary>The list whose add button sits in the header, when the section is that one list.</summary>
    public ListFieldViewModel? HeaderList => Fields is [ListFieldViewModel list] ? list : null;

    public bool HasHeaderList => HeaderList is not null;

    public IReadOnlyList<FieldViewModel> Fields { get; }

    /// <summary>Picks the map cell this section holds by clicking it.</summary>
    public AsyncRelayCommand? PickTileCommand { get; init; }

    public bool CanPickTile => PickTileCommand is not null;

    public string PickTileName => $"Pick {Title} on map";

    public bool IsVisible => Fields.Any(static item => item.IsVisible);

    public void Changed() => OnPropertyChanged(nameof(IsVisible));
}
