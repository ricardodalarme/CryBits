using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The selected entry.</summary>
public sealed partial class EntryPaneView : UserControl
{
    /// <summary>Creates the view.</summary>
    public EntryPaneView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
