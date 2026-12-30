using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The form of one dialogue line and its choices.</summary>
public sealed partial class DialogueNodeView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DialogueNodeView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
