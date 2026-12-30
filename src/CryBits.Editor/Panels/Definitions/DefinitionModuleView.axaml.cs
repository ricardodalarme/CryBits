using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The Definitions screen.</summary>
public sealed partial class DefinitionModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DefinitionModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
