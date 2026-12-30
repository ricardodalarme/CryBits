using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class TextFieldView : UserControl
{
    public TextFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
