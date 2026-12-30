using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>One previewed hit.</summary>
public sealed partial class HitPreviewView : UserControl
{
    /// <summary>Creates the view.</summary>
    public HitPreviewView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
