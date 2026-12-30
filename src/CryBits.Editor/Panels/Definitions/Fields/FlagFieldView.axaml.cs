using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class FlagFieldView : UserControl
{
    public FlagFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
