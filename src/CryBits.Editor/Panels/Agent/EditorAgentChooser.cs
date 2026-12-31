using System.Globalization;
using Avalonia.Controls;

namespace CryBits.Editor.Panels.Agent;

/// <summary>Picks an option of a combo box, list or tab control by its text or position.</summary>
internal static class EditorAgentChooser
{
    public static void Choose(Control control, string value, string name)
    {
        switch (control)
        {
            case ComboBox combo:
            {
                var item = FindOption(Options(combo.ItemsSource, combo.Items), value, name);
                combo.SelectedItem = item;
                combo.IsDropDownOpen = false;
                break;
            }
            case ListBox list:
            {
                var item = FindOption(Options(list.ItemsSource, list.Items), value, name);
                list.SelectedItem = item;
                break;
            }
            case TabControl tabs:
            {
                var tab = tabs
                    .Items.OfType<TabItem>()
                    .FirstOrDefault(candidate =>
                        string.Equals(EditorAgentControls.Header(candidate), value, StringComparison.OrdinalIgnoreCase)
                    );
                if (tab is null)
                {
                    var headers = string.Join(", ", tabs.Items.OfType<TabItem>().Select(EditorAgentControls.Header));
                    throw new InvalidOperationException(
                        $"not found: '{value}' is not a tab of '{name}'. Tabs: {headers}."
                    );
                }

                tabs.SelectedItem = tab;
                break;
            }
            default:
                throw new InvalidOperationException(
                    $"not a chooser: '{name}' is a {EditorAgentControls.KindOf(control)}."
                );
        }
    }

    private static IEnumerable<object> Options(System.Collections.IEnumerable? source, ItemCollection items) =>
        (source ?? items).Cast<object>();

    private static object FindOption(IEnumerable<object> options, string value, string name)
    {
        List<object> all = [.. options];
        var match = all.FirstOrDefault(item =>
            string.Equals(EditorAgentControls.DataLabel(item), value, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.ToString(), value, StringComparison.OrdinalIgnoreCase)
        );
        if (match is not null)
        {
            return match;
        }

        if (
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ordinal)
            && ordinal >= 1
            && ordinal <= all.Count
        )
        {
            return all[ordinal - 1];
        }

        var labels = string.Join(", ", all.Select(EditorAgentControls.DataLabel));
        throw new InvalidOperationException($"not found: '{value}' is not an option of '{name}'. Options: {labels}.");
    }
}
