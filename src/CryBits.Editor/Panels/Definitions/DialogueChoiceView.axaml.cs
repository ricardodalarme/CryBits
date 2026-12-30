using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The form of one dialogue line and its choices.</summary>
internal sealed partial class DialogueChoiceView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DialogueChoiceView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
