using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Forms;

internal sealed partial class ColorFieldView : UserControl
{
    public ColorFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
