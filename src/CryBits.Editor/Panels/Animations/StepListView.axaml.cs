using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The steps of the chosen animation.</summary>
public sealed partial class StepListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public StepListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
