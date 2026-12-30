using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Shell;

/// <summary>The Problems and Play log tabs under the module.</summary>
public sealed partial class ProblemsDock : UserControl
{
    /// <summary>Creates the view.</summary>
    public ProblemsDock()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
