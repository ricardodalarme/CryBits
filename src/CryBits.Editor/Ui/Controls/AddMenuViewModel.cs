namespace CryBits.Editor.Ui.Controls;

/// <summary>A button that offers what can be added, grouped and searchable.</summary>
internal sealed class AddMenuViewModel : ViewModelBase
{
    public AddMenuViewModel(string text, string name, IEnumerable<(string Group, string Label, Action Pick)> entries)
    {
        Text = text;
        Name = name;
        Items = [.. entries.Select(static entry => new AddMenuItem(entry.Group, entry.Label, entry.Pick))];
    }

    public string Text { get; }

    public string Name { get; }

    public IReadOnlyList<AddMenuItem> Items { get; }

    public RelayCommand<AddMenuItem> PickCommand { get; } = new(static item => item.Pick());
}

internal sealed record AddMenuItem(string Group, string Label, Action Pick);
