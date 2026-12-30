using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Kinds;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>What names the definition, as links.</summary>
internal sealed class UsedByPanelViewModel(DefinitionEditorContext context, ContentType kind, Func<Guid> id)
    : SidePanelViewModel
{
    public IReadOnlyList<UseRow> Rows
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public override void Refresh(object? definition, ContentSnapshot draft)
    {
        var self = id();
        var rows = new List<UseRow>();
        foreach (var usage in ContentReferences.UsesOfDefinition(draft, kind.RecordType, self))
        {
            var user = Guid.Parse(usage.Id);
            if (user == self)
            {
                continue;
            }

            var type = ContentType.Find(usage.Kind, draft.Definitions.ModuleCatalogs.Select(TypeOf));
            var path = type is null ? DocumentPath.Map(new MapId(user)) : DocumentPath.Definition(type, user);
            var name = type is null ? DefinitionNames.FindMap(draft, user) : DefinitionNames.Find(draft, type, user);
            rows.Add(Row(name ?? usage.Source, type?.Title ?? "Map", path));
        }

        // A stat is named by its key, in item modifiers and formulas, not by its identity.
        if (definition is StatDefinition stat)
        {
            rows.AddRange(KeyUses(draft, stat));
        }

        Rows = [.. rows.OrderBy(static row => row.Kind, StringComparer.Ordinal).ThenBy(static row => row.Name)];
        IsVisible = definition is not null;
    }

    private static ContentType TypeOf(IDefinitionCatalog catalog) => ContentType.Of(catalog.DefinitionType);

    private UseRow Row(string name, string kindTitle, DocumentPath path) =>
        new(name, kindTitle, new RelayCommand(() => context.Navigate(path)));

    private IEnumerable<UseRow> KeyUses(ContentSnapshot draft, StatDefinition stat)
    {
        foreach (var item in draft.Definitions.Items.Items)
        {
            if (item.StatModifiers.Any(modifier => modifier.StatKey == stat.Key))
            {
                var type = ContentType.Of(item.GetType());
                var name = DefinitionNames.Find(draft, type, item.Id.Value)!;
                yield return Row(name, "Item", DocumentPath.Definition(item.Id));
            }
        }

        foreach (var other in draft.Definitions.Stats.Items)
        {
            if (
                other.Id != stat.Id
                && other.Formula is { } formula
                && StatFormula.TryValidate(formula, out var identifiers, out _)
                && identifiers.Contains(stat.Key)
            )
            {
                var type = ContentType.Of<StatDefinition>();
                var name = DefinitionNames.Find(draft, type, other.Id.Value)!;
                yield return Row(name, "Stat formula", DocumentPath.Definition(other.Id));
            }
        }
    }
}
