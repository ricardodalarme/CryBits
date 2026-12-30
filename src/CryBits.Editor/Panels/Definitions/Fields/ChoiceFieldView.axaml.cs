using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class ChoiceFieldView : UserControl
{
    public ChoiceFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
