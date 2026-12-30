using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed partial class ReferenceFieldView : UserControl
{
    public ReferenceFieldView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
