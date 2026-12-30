using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Start;

/// <summary>The CryBits mark and name; the name takes the theme's text colour.</summary>
public sealed partial class CryBitsLogo : UserControl
{
    /// <summary>Creates the logo.</summary>
    public CryBitsLogo()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
