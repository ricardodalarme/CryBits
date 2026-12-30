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

    public IReadOnlyList<FieldViewModel> Fields { get; }

    public bool IsVisible => Fields.Any(static item => item.IsVisible);

    public void Changed() => OnPropertyChanged(nameof(IsVisible));
}
