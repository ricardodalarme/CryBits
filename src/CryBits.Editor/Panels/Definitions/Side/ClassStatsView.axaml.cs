using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Side;

internal sealed partial class ClassStatsView : UserControl
{
    public ClassStatsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
