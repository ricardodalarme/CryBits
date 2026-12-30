using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class OneRowView : UserControl
{
    public OneRowView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
