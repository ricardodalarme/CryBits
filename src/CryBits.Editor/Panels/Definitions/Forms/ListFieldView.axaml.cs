using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Nox.Avalonia;

namespace CryBits.Editor.Panels.Definitions.Forms;

internal sealed partial class ListFieldView : UserControl
{
    public ListFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void OnRuleLoaded(object? sender, RoutedEventArgs e) => NameRowActions(sender);

    private void OnRuleChanged(object? sender, EventArgs e) => NameRowActions(sender);

    // Nox names a row's buttons after the builder, with one text for every row; agents need the row in the name.
    private static void NameRowActions(object? sender)
    {
        if (sender is not Control { DataContext: ListRowViewModel rule } content)
        {
            return;
        }

        var row = content.FindAncestorOfType<Nox.Avalonia.RuleRow>();
        foreach (var button in row?.GetVisualDescendants().OfType<RuleActionButton>() ?? [])
        {
            if (button.TemplatedParent == row)
            {
                AutomationProperties.SetName(
                    button,
                    button.Action switch
                    {
                        "up" => rule.UpName,
                        "down" => rule.DownName,
                        _ => rule.RemoveName,
                    }
                );
            }
        }
    }
}
