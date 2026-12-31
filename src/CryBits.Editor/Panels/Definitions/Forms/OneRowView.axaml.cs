using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Forms;

internal sealed partial class OneRowView : UserControl
{
    public OneRowView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
