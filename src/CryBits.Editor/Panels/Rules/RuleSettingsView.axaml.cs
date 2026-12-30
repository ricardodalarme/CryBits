using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>Every setting, by group.</summary>
public sealed partial class RuleSettingsView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RuleSettingsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
