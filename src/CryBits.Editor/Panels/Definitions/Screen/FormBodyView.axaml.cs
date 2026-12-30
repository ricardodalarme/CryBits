using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Screen;

internal sealed partial class FormBodyView : UserControl
{
    public FormBodyView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
