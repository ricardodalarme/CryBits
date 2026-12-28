using CryBits.Client.Interface;
using CryBits.Client.Inventory;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Screens;

// Moves between the item squares of the open item windows with the keyboard and gamepad.
internal static class GridKeys
{
    public static void Read(ScreenKeys keys, ItemGrids grids)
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
        if (hotbarSlot >= 0 && ui.ActiveGridName == ItemGridNames.Inventory && ui.SelectedCell >= 0)
        {
            grids.Apply(
                new ItemGridDrop(
                    ItemGridNames.Inventory,
                    ui.SelectedCell,
                    ItemGridNames.Hotbar,
                    hotbarSlot,
                    Split: false
                )
            );
        }
    }
}
