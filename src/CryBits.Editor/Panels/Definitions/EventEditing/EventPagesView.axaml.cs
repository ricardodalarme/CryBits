using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventPagesView : UserControl
{
    public EventPagesView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
