namespace CryBits.Editor.Ui.Controls;

/// <summary>A button that offers what can be added, grouped and searchable.</summary>
internal sealed class AddMenuViewModel : ViewModelBase
{
    private readonly IReadOnlyList<(string Group, AddMenuItem Item)> _entries;

    public AddMenuViewModel(string text, string name, IEnumerable<(string Group, string Label, Action Pick)> entries)
    {
        Text = text;
        Name = name;
        _entries =
        [
            .. entries.Select(entry =>
                (entry.Group, new AddMenuItem(entry.Label, $"{name}: {entry.Label}", new RelayCommand(entry.Pick)))
            ),
        ];
        Groups = Filtered();
    }

    public string Text { get; }

    public string Name { get; }

    public string SearchName => $"Search {Name}";

    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                Groups = Filtered();
            }
        }
    } = string.Empty;

    public IReadOnlyList<AddMenuGroup> Groups
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    private AddMenuGroup[] Filtered() =>
        [
            .. _entries
                .Where(entry => entry.Item.Label.Contains(Search ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                .GroupBy(static entry => entry.Group, StringComparer.Ordinal)
                .Select(static group => new AddMenuGroup(group.Key, [.. group.Select(static entry => entry.Item)])),
        ];
}

internal sealed record AddMenuGroup(string Title, IReadOnlyList<AddMenuItem> Items);

internal sealed record AddMenuItem(string Label, string Name, RelayCommand Command)
{
    public override string ToString() => Label;
}
