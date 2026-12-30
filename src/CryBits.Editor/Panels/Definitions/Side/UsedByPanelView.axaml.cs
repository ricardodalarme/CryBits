using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Side;

internal sealed partial class UsedByPanelView : UserControl
{
    public UsedByPanelView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
