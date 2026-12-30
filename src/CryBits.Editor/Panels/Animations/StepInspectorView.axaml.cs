using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Animations;

/// <summary>What the chosen step does.</summary>
public sealed partial class StepInspectorView : UserControl
{
    /// <summary>Creates the view.</summary>
    public StepInspectorView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
