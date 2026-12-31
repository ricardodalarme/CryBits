using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventCommandListView : UserControl
{
    public EventCommandListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
