using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class CellsView : UserControl
{
    public CellsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
