using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Validation;

/// <summary>The selected problem.</summary>
public sealed partial class SelectedProblemView : UserControl
{
    /// <summary>Creates the view.</summary>
    public SelectedProblemView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
