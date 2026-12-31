using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventInspectorView : UserControl
{
    public EventInspectorView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
