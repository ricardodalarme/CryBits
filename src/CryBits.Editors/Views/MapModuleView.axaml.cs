using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editors.Views;

/// <summary>
/// The Maps module view: palette, Skia canvas, and tile inspector.
/// </summary>
public sealed partial class MapModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public MapModuleView() => AvaloniaXamlLoader.Load(this);
}
