using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Side;

internal sealed partial class PreviewPanelView : UserControl
{
    public PreviewPanelView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
