using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Validation;

/// <summary>The totals and the problems.</summary>
public sealed partial class ValidationListView : UserControl
{
    /// <summary>Creates the view.</summary>
    public ValidationListView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
