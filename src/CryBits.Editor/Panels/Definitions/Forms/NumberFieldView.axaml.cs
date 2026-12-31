using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Forms;

internal sealed partial class NumberFieldView : UserControl
{
    public NumberFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
