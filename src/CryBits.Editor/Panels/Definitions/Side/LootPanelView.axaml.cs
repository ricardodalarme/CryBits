using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Side;

internal sealed partial class LootPanelView : UserControl
{
    public LootPanelView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
