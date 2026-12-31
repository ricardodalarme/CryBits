using System.Collections;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;
using Nox.Avalonia;

namespace CryBits.Editor.Ui.Controls;

internal sealed partial class AddMenuView : UserControl
{
    public AddMenuView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // The menu names its search box by the hint and each row by its label alone. Lists share labels, so agents
    // and tests need the name of the list too.
    private void OnMenuTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        if (sender is not SearchMenu { DataContext: AddMenuViewModel model })
        {
            return;
        }

        if (e.NameScope.Find<TextBox>("PART_Search") is { } search)
        {
            AutomationProperties.SetName(search, $"Search {model.Name}");
        }

        if (e.NameScope.Find<Panel>("PART_Items") is { } items)
        {
            NameRows(items.Children, model.Name);
            items.Children.CollectionChanged += (_, change) => NameRows(change.NewItems, model.Name);
        }
    }

    private static void NameRows(IEnumerable? rows, string menu)
    {
        foreach (var row in rows?.OfType<Button>() ?? [])
        {
            AutomationProperties.SetName(row, $"{menu}: {row.Content}");
        }
    }
}
