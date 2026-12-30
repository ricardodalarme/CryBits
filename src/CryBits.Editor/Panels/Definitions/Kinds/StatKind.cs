using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Stats;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Stats, with what an example character would have.</summary>
internal static class StatKind
{
    public static DefinitionKind Create(string group) =>
        new(typeof(StatDefinition), group)
        {
            Panels = static (_, _) =>
                [
                    new FactsPanelViewModel(
                        "Stat example",
                        static (_, content) => Example(content),
                        "A level 1 character of the first class, with no equipment."
                    ),
                ],
        };

    public static IReadOnlyList<Fact> Example(ContentSnapshot content)
    {
        if (content.Definitions.Stats.Count == 0)
        {
            return [];
        }

        var classes = content.Definitions.Classes.Items;
        var values = StatEstimate.Of(content, classes.Count > 0 ? classes[0] : null, 1, []);
        var custom = content
            .Definitions.Stats.Items.OrderBy(static stat => stat.SortOrder)
            .ThenBy(static stat => stat.Id)
            .Select(static stat => stat.Key);
        return
        [
            .. BuiltInStats
                .Keys.Concat(custom)
                .Select(key => new Fact(
                    StatNames.Of(content, key),
                    values.TryGetValue(key, out var value) ? value.ToString(CultureInfo.InvariantCulture) : "?"
                )),
        ];
    }
}
