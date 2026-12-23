using Gum.DataTypes;
using Gum.Managers;
using Gum.Wireframe;
using RenderingLibrary.Graphics;

namespace CryBits.Client.Interface;

/// <summary>Where the cells of an item grid go on screen.</summary>
public static class ItemGridPlacement
{
    /// <summary>
    /// Turns off stacking, because cells are placed absolutely. Do it on every refresh: the same list is a
    /// button list while it has no items, which stacks its rows.
    /// </summary>
    /// <param name="container">The grid container.</param>
    public static void PrepareContainer(GraphicalUiElement container)
    {
        ArgumentNullException.ThrowIfNull(container);
        container.ChildrenLayout = ChildrenLayout.Regular;
        container.WrapsChildren = false;
    }

    /// <summary>Puts one cell visual on its square.</summary>
    /// <param name="visual">The cell.</param>
    /// <param name="cell">The square, relative to the container.</param>
    public static void Place(GraphicalUiElement visual, ItemGridCell cell)
    {
        ArgumentNullException.ThrowIfNull(visual);
        visual.XUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall;
        visual.YUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall;
        visual.XOrigin = HorizontalAlignment.Left;
        visual.YOrigin = VerticalAlignment.Top;
        visual.X = cell.X;
        visual.Y = cell.Y;
        visual.Width = cell.Width;
        visual.WidthUnits = DimensionUnitType.Absolute;
        visual.Height = cell.Height;
        visual.HeightUnits = DimensionUnitType.Absolute;
    }
}
