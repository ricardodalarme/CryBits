using CryBits.Client.Interface;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Screens;

/// <summary>The item grids the base grid keys move and activate.</summary>
public interface IGridKeysTarget
{
    /// <summary>The list name of the bag's grid.</summary>
    string InventoryGrid { get; }

    /// <summary>The list name of the quick-access bar's grid.</summary>
    string HotbarGrid { get; }

    /// <summary>Applies one drag between grids.</summary>
    /// <param name="drop">The source and target cells.</param>
    /// <returns><see langword="true"/> when a request or local change was started.</returns>
    bool Apply(ItemGridDrop drop);
}

// Moves between the item squares of the open item windows with the keyboard and gamepad.
internal static class GridKeys
{
    public static void Read(ScreenKeys keys, IGridKeysTarget grids)
    {
        var ui = keys.Ui;
        if (keys.Pressed(Keys.Tab) || keys.PadPressed(Buttons.RightShoulder))
        {
            ui.NextGrid();
        }

        if (keys.Pressed(Keys.Up) || keys.PadPressed(Buttons.DPadUp))
        {
            ui.NavigateGrid(ItemGridDirection.Up);
        }

        if (keys.Pressed(Keys.Down) || keys.PadPressed(Buttons.DPadDown))
        {
            ui.NavigateGrid(ItemGridDirection.Down);
        }

        if (keys.Pressed(Keys.Left) || keys.PadPressed(Buttons.DPadLeft))
        {
            ui.NavigateGrid(ItemGridDirection.Left);
        }

        if (keys.Pressed(Keys.Right) || keys.PadPressed(Buttons.DPadRight))
        {
            ui.NavigateGrid(ItemGridDirection.Right);
        }

        if (keys.Pressed(Keys.X) || keys.PadPressed(Buttons.X))
        {
            ui.BeginGridMove();
        }

        if (keys.Pressed(Keys.E))
        {
            ui.EquipGrid();
        }

        if (keys.PadPressed(Buttons.Y))
        {
            ui.EquipOrSplitGrid();
        }

        if (keys.Pressed(Keys.Enter) || keys.Pressed(Keys.Space) || keys.PadPressed(Buttons.A))
        {
            var split =
                !keys.PadPressed(Buttons.A)
                && (keys.Keyboard.IsKeyDown(Keys.LeftShift) || keys.Keyboard.IsKeyDown(Keys.RightShift));
            ui.ActivateGrid(split);
        }

        if (keys.PadPressed(Buttons.Back))
        {
            ui.CancelGrid();
        }

        // A number key over a bag square binds it to that hotbar slot.
        var hotbarSlot = keys.PressedHotbarSlot();
        if (hotbarSlot >= 0 && ui.ActiveGridName == grids.InventoryGrid && ui.SelectedCell >= 0)
        {
            grids.Apply(
                new ItemGridDrop(grids.InventoryGrid, ui.SelectedCell, grids.HotbarGrid, hotbarSlot, Split: false)
            );
        }
    }
}
