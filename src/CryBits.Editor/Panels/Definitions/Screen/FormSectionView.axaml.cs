using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Screen;

internal sealed partial class FormSectionView : UserControl
{
    public FormSectionView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
