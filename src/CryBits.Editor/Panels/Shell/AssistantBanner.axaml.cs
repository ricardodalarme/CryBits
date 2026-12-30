using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Shell;

/// <summary>What the AI assistant is doing, and a way to stop it.</summary>
public sealed partial class AssistantBanner : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssistantBanner()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
