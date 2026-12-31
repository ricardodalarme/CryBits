using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventPageSettingsView : UserControl
{
    public EventPageSettingsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
