using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventCommandBarView : UserControl
{
    public EventCommandBarView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
