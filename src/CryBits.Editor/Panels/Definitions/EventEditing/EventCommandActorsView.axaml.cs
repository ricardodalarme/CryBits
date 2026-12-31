using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventCommandActorsView : UserControl
{
    public EventCommandActorsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
