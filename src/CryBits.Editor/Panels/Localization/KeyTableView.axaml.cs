using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The key table.</summary>
public sealed partial class KeyTableView : UserControl
{
    /// <summary>Creates the view.</summary>
    public KeyTableView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
