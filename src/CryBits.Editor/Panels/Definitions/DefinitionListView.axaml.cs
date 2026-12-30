using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions;

internal sealed partial class DefinitionListView : UserControl
{
    public DefinitionListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
