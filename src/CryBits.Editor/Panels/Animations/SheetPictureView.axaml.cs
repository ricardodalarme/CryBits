using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The whole sheet, to pick pictures from.</summary>
public sealed partial class SheetPictureView : UserControl
{
    /// <summary>Creates the view.</summary>
    public SheetPictureView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<SheetPictureControl>("Sheet")!.Picked += (_, at) =>
            (DataContext as AnimationsViewModel)?.Timeline.PickPicture(at.X, at.Y);
    }
}
