using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Rules;

/// <summary>What grows with the level.</summary>
public sealed partial class LevelCurvesView : UserControl
{
    /// <summary>Creates the view.</summary>
    public LevelCurvesView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
