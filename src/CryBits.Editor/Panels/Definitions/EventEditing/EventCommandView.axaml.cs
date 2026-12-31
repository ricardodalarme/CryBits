using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventCommandView : UserControl
{
    public EventCommandView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
