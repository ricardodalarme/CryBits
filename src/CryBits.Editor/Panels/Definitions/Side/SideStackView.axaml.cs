using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Side;

internal sealed partial class SideStackView : UserControl
{
    public SideStackView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
