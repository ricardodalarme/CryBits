using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

internal sealed partial class EventPageConditionsView : UserControl
{
    public EventPageConditionsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
