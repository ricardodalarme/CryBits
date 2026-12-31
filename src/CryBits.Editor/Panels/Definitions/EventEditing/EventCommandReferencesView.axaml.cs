using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventCommandReferencesView : UserControl
{
    public EventCommandReferencesView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
