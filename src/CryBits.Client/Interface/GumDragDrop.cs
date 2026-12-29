using Gum;
using Gum.DataTypes;
using Gum.Forms;
using Gum.GueDeriving;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using RenderingLibrary.Graphics;

namespace CryBits.Client.Interface;

/// <summary>Picking up, dragging and dropping item stacks, and dragging the movable windows.</summary>
internal sealed class GumDragDrop(GumInterface view)
{
    private const float DragThreshold = 4f;

    private Drag? _drag;
    private Press? _press;
    private WindowDrag? _windowDrag;
    private ContainerRuntime? _preview;

    internal bool HasKeyboardPick => _drag is { Pointer: false };

    internal void Reset()
    {
        _drag = null;
        _press = null;
        _windowDrag = null;
        _preview = null;
    }

    internal bool BeginKeyboardPick()
    {
        if (view.Focus.EnsureActiveGrid() is not { Model: { HasSelection: true } model } grid)
        {
            return false;
        }

        if (!grid.BeginDrag(model.SelectedIndex))
        {
            return false;
        }

        _drag = new Drag(grid, model.SelectedIndex, Pointer: false);
        ShowPreview(grid, model.SelectedIndex);
        PlaceKeyboardPreview();
        return true;
    }

    internal bool DropPicked(bool split)
    {
        if (
            _drag is not { Pointer: false } picked
            || view.Focus.EnsureActiveGrid() is not { Model: { HasSelection: true } model } target
        )
        {
            return false;
        }

        CompleteDrop(picked.Grid, picked.Index, target, model.SelectedIndex, split);
        return true;
    }

    internal bool CancelKeyboardPick()
    {
        if (_drag is not { Pointer: false } picked)
        {
            return false;
        }

        picked.Grid.CancelDrag();
        ClearDrag();
        return true;
    }

    internal void UpdatePointer()
    {
        if (view.Loader.Root is null)
        {
            return;
        }

        var cursor = GumService.Default.Cursor;
        var x = cursor.XRespectingGumZoomAndBounds();
        var y = cursor.YRespectingGumZoomAndBounds();

        if (_preview is not null)
        {
            if (_drag is { Pointer: true })
            {
                PlacePreview(x, y);
            }
            else
            {
                PlaceKeyboardPreview();
            }
        }

        if (_windowDrag is not null)
        {
            if (cursor.PrimaryDown)
            {
                _windowDrag.MoveTo(x, y);
            }
            else
            {
                FinishWindowDrag(_windowDrag);
            }

            return;
        }

        if (cursor.PrimaryPush && TryStartWindowDrag(x, y))
        {
            _press = null;
            return;
        }

        if (cursor.PrimaryPush)
        {
            _press = null;
            if (view.Binder.GridAt(x, y, out var grid, out var index) && grid is not null)
            {
                view.Focus.SetActiveGrid(grid);
                grid.Select(index);
                if (!grid.Model.IsBusy)
                {
                    _press = new Press(grid, index, x, y);
                }
            }
        }

        if (cursor.PrimaryDown && _drag is null && _press is { } press)
        {
            if (MathF.Abs(x - press.X) >= DragThreshold || MathF.Abs(y - press.Y) >= DragThreshold)
            {
                if (press.Grid.BeginDrag(press.Index))
                {
                    _drag = new Drag(press.Grid, press.Index, Pointer: true);
                    ShowPreview(press.Grid, press.Index);
                }

                _press = null;
            }
        }

        if (cursor.PrimaryDown)
        {
            return;
        }

        if (_drag is { Pointer: true } || _press is not null)
        {
            CompletePointerRelease();
        }
    }

    internal void PlaceKeyboardPreview()
    {
        if (_preview is null || view.Focus.ActiveGrid is not { } grid)
        {
            return;
        }

        var index = grid.Model.SelectedIndex;
        if (grid.TryCellCenter(index, out var x, out var y))
        {
            PlacePreview(x, y);
        }
    }

    private bool TryStartWindowDrag(float x, float y)
    {
        if (view.Loader.Root is null)
        {
            return false;
        }

        foreach (var name in GumScreenLoader.MovableWindows)
        {
            var title = view.Loader.Find(name + "Title");
            if (title is null || title.AbsoluteWidth <= 0f || title.AbsoluteHeight <= 0f)
            {
                continue;
            }

            if (
                x < title.AbsoluteLeft
                || x > title.AbsoluteLeft + title.AbsoluteWidth
                || y < title.AbsoluteTop
                || y > title.AbsoluteTop + title.AbsoluteHeight
            )
            {
                continue;
            }

            if (title.Parent is not GraphicalUiElement window)
            {
                continue;
            }

            _windowDrag = new WindowDrag(name, window, x, y);
            return true;
        }

        return false;
    }

    private void FinishWindowDrag(WindowDrag drag)
    {
        _windowDrag = null;
        if (!drag.Moved)
        {
            return;
        }

        view.Loader.NotifyWindowMoved(drag.Name, drag.Element.X, drag.Element.Y);
    }

    private void CompletePointerRelease()
    {
        var cursor = GumService.Default.Cursor;
        var x = cursor.XRespectingGumZoomAndBounds();
        var y = cursor.YRespectingGumZoomAndBounds();

        if (_drag is { Pointer: true } drag)
        {
            if (
                view.Binder.GridAt(x, y, out var target, out var index)
                && target is not null
                && !(ReferenceEquals(target, drag.Grid) && index == drag.Index)
            )
            {
                CompleteDrop(drag.Grid, drag.Index, target, index, SplitHeld());
            }
            else
            {
                drag.Grid.CancelDrag();
                ClearDrag();
            }

            _press = null;
            return;
        }

        if (_press is { } press)
        {
            if (
                view.Binder.GridAt(x, y, out var target, out var index)
                && ReferenceEquals(target, press.Grid)
                && index == press.Index
            )
            {
                press.Grid.Activate(press.Index);
            }

            _press = null;
        }
    }

    private void CompleteDrop(ItemGrid source, int from, ItemGrid target, int to, bool split)
    {
        source.EndDrag();
        ClearDrag();
        if (target.Model.IsBusy || source.Model.IsBusy)
        {
            return;
        }

        view.Focus.SetActiveGrid(target);
        target.Select(to);
        source.Drop(new ItemGridDrop(source.Name, from, target.Name, to, split));
    }

    private void ShowPreview(ItemGrid source, int index)
    {
        RemovePreview();
        if (view.Loader.Root is null || source.SlotAt(index) is not { IsEmpty: false } slot)
        {
            return;
        }

        var preview = new ContainerRuntime
        {
            Name = "DragPreview",
            Width = source.CellWidth,
            WidthUnits = DimensionUnitType.Absolute,
            Height = source.CellHeight,
            HeightUnits = DimensionUnitType.Absolute,
            XUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall,
            YUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall,
            HasEvents = false,
        };
        var back = new RectangleRuntime
        {
            WidthUnits = DimensionUnitType.RelativeToParent,
            Width = 0,
            HeightUnits = DimensionUnitType.RelativeToParent,
            Height = 0,
            IsFilled = true,
            FillColor = new Color(40, 46, 62, 235),
        };
        var iconSize = ItemGrid.IconSize(source.CellWidth, source.CellHeight);
        var icon = new SpriteRuntime
        {
            Width = iconSize,
            WidthUnits = DimensionUnitType.Absolute,
            Height = iconSize,
            HeightUnits = DimensionUnitType.Absolute,
            Visible = slot.Icon is not null,
        };
        if (slot.Icon is { } id)
        {
            icon.Texture = view.Binder.Icon(id);
        }

        Anchor(icon, HorizontalAlignment.Center, VerticalAlignment.Center);
        var badge = new TextRuntime
        {
            Font = Tooltip.Font,
            FontSize = 10,
            Text = slot.Badge,
            Visible = slot.Badge.Length > 0,
            WidthUnits = DimensionUnitType.RelativeToChildren,
            Width = 0,
            HeightUnits = DimensionUnitType.RelativeToChildren,
            Height = 0,
        };
        Anchor(badge, HorizontalAlignment.Right, VerticalAlignment.Bottom);
        badge.X = -3;
        badge.Y = -2;

        preview.Children.Add(back);
        preview.Children.Add(icon);
        preview.Children.Add(badge);
        view.Loader.Root.Children.Add(preview);
        _preview = preview;
    }

    private void PlacePreview(float x, float y)
    {
        if (_preview is null)
        {
            return;
        }

        _preview.X = x - (_preview.Width / 2f);
        _preview.Y = y - (_preview.Height / 2f);
    }

    private void ClearDrag()
    {
        _drag = null;
        RemovePreview();
    }

    private void RemovePreview()
    {
        if (_preview is null)
        {
            return;
        }

        view.Loader.Root?.Children.Remove(_preview);
        _preview = null;
    }

    private static bool SplitHeld()
    {
        var keyboard = FormsUtilities.Keyboard;
        return keyboard is not null && (keyboard.IsShiftDown || keyboard.IsCtrlDown);
    }

    private static void Anchor(GraphicalUiElement child, HorizontalAlignment x, VerticalAlignment y)
    {
        child.XOrigin = x;
        child.YOrigin = y;
        child.XUnits =
            x == HorizontalAlignment.Center
                ? Gum.Converters.GeneralUnitType.PixelsFromMiddle
                : Gum.Converters.GeneralUnitType.PixelsFromLarge;
        child.YUnits =
            y == VerticalAlignment.Center
                ? Gum.Converters.GeneralUnitType.PixelsFromMiddle
                : Gum.Converters.GeneralUnitType.PixelsFromLarge;
    }

    private sealed record Drag(ItemGrid Grid, int Index, bool Pointer);

    private readonly record struct Press(ItemGrid Grid, int Index, float X, float Y);

    private sealed class WindowDrag
    {
        private readonly float _startX;
        private readonly float _startY;
        private readonly float _originX;
        private readonly float _originY;

        public WindowDrag(string name, GraphicalUiElement element, float startX, float startY)
        {
            Name = name;
            Element = element;
            _startX = startX;
            _startY = startY;
            _originX = element.X;
            _originY = element.Y;
        }

        public string Name { get; }

        public GraphicalUiElement Element { get; }

        public bool Moved { get; private set; }

        public void MoveTo(float x, float y)
        {
            var dx = x - _startX;
            var dy = y - _startY;
            if (!Moved && MathF.Abs(dx) < DragThreshold && MathF.Abs(dy) < DragThreshold)
            {
                return;
            }

            Moved = true;
            Element.X = _originX + dx;
            Element.Y = _originY + dy;
        }
    }
}
