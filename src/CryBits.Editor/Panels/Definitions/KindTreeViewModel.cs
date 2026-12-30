using CryBits.Content.Catalogs;
using CryBits.Editor.Panels.Definitions.Kinds;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The kinds in their groups.</summary>
public sealed class KindTreeViewModel : ViewModelBase
{
    private bool _selecting;

    /// <summary>The groups, top to bottom.</summary>
    public IReadOnlyList<KindGroupViewModel> Groups
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    internal event Action<ContentType>? Chosen;

    internal void Show(DefinitionKindCatalog catalog, IReadOnlyList<ContentType> kinds, ContentType selected)
    {
        var folded = Groups.Where(static group => !group.IsExpanded).Select(static group => group.Title).ToHashSet();
        var order = catalog.Kinds.Select(static kind => kind.Type).ToList();
        var groups = kinds
            .OrderBy(kind => order.IndexOf(kind.RecordType) is var at && at < 0 ? int.MaxValue : at)
            .GroupBy(kind => catalog.For(kind).Group)
            .Select(group => new KindGroupViewModel(group.Key, [.. group.Select(static kind => new KindRow(kind))]))
            .ToArray();
        foreach (var group in groups)
        {
            group.IsExpanded = !folded.Contains(group.Title);
            group.Chosen += Choose;
        }

        Groups = groups;
        Select(selected);
    }

    internal void Select(ContentType kind)
    {
        _selecting = true;
        try
        {
            foreach (var group in Groups)
            {
                group.Selected = group.Kinds.FirstOrDefault(row => row.Kind == kind);
            }
        }
        finally
        {
            _selecting = false;
        }
    }

    private void Choose(KindRow row)
    {
        if (!_selecting)
        {
            Chosen?.Invoke(row.Kind);
        }
    }
}
