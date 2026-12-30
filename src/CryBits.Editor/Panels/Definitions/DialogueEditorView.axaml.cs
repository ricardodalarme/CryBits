using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions;

internal sealed partial class DialogueEditorView : UserControl
{
    public DialogueEditorView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
