using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class ListFieldView : UserControl
{
    public ListFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
