using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class FlagsFieldView : UserControl
{
    public FlagsFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
