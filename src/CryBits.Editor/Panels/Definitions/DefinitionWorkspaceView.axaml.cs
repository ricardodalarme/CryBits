using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions;

internal sealed partial class DefinitionWorkspaceView : UserControl
{
    public DefinitionWorkspaceView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
