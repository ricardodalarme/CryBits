using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The list of setting groups.</summary>
public sealed partial class RuleGroupListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RuleGroupListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
