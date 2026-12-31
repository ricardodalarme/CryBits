using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

public sealed partial class EventEditorView : UserControl
{
    public EventEditorView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
