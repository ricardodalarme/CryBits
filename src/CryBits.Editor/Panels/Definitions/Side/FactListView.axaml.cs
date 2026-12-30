using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.Side;

internal sealed partial class FactListView : ItemsControl
{
    public FactListView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    protected override Type StyleKeyOverride => typeof(ItemsControl);
}
