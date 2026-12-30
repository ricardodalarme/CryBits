using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions;

internal sealed partial class KindTreeView : UserControl
{
    public KindTreeView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
