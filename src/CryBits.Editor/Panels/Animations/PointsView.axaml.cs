using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Animations;

/// <summary>Where the hand and head are on the chosen picture.</summary>
public sealed partial class PointsView : UserControl
{
    /// <summary>Creates the view.</summary>
    public PointsView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<AnchorControl>("Anchor")!.Picked += (_, at) =>
            (DataContext as AnimationAnchorEditor)?.PlacePoint(at.X, at.Y);
    }
}
