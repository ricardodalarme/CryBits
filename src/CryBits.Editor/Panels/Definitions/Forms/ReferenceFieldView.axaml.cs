using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Forms;

internal sealed partial class ReferenceFieldView : UserControl
{
    public ReferenceFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
