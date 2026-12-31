using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Forms;

internal sealed partial class CellsView : UserControl
{
    public CellsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
