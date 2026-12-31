using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>Conditions and effects in the words their pickers show.</summary>
internal static class DialogueRuleText
{
    /// <summary>One phrase for each rule of a list, such as "Has item (Item: Potion, Amount: 2)".</summary>
    internal static IEnumerable<string> Of(PropertyGridListValue value, IReadOnlyList<FormColumn> columns)
    {
        foreach (var row in value.Rows)
        {
            if (row.Values is not [var kind, ..])
            {
                continue;
            }

            var details = new List<string>();
            for (var column = 1; column < columns.Count && column < row.Values.Length; column++)
            {
                // What every rule has, such as chance and delay, is said only when it was changed.
                var unchanged =
                    Equals(row.Values[column], columns[column].DefaultValue)
                    && columns[column].DisplayName is not ("Value" or "Amount");
                if (unchanged || columns[column].VisibleFor?.Invoke(kind) == false)
                {
                    continue;
                }

                var text = row.Values[column] switch
                {
                    PropertyGridListValue nested => string.Join("; ", Of(nested, columns[column].NestedColumns ?? [])),
                    ReferenceChoice { IsNone: true } => string.Empty,
                    bool flag => flag ? "yes" : string.Empty,
                    var other => other?.ToString() ?? string.Empty,
                };
                if (text.Length > 0)
                {
                    details.Add($"{columns[column].DisplayName}: {text}");
                }
            }

            yield return details.Count == 0 ? $"{kind}" : $"{kind} ({string.Join(", ", details)})";
        }
    }
}
