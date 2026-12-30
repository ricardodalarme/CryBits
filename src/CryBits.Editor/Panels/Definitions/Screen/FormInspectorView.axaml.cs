using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Screen;

internal sealed partial class FormInspectorView : UserControl
{
    public FormInspectorView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
