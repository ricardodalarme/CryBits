using System.Globalization;
using CryBits.Client.Script;
using CryBits.Client.Settings;
using CryBits.Core.Ids;
using Gum;
using Gum.DataTypes;
using Gum.Forms;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Managers;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using RenderingLibrary.Graphics;

namespace CryBits.Client.Interface;

/// <summary>Shows the screens of a Gum project and keeps their named widgets up to date.</summary>
public sealed partial class GumInterface
{
    private const string ButtonComponent = "Controls/ButtonStandard";
    private const float DragThreshold = 4f;
    private const float PreferredRowHeight = 28f;
    private const float PortraitRowHeight = 42f;

    private static readonly string[] MovableWindows =
    [
        "InventoryWindow",
        "CharacterWindow",
        "ShopWindow",
        "BankWindow",
        "CraftingWindow",
        "QuestLogWindow",
        "HotbarWindow",
        "PartyWindow",
        "TradeWindow",
        "SettingsWindow",
        "KeyBindingsWindow",
        "CombatLogWindow",
        "SpellBookWindow",
        "MapWindow",
    ];

    private readonly InterfaceBindings _bindings;
    private readonly GumProjectSave _project;
    private readonly Func<AssetId, Texture2D?> _icons;
    private readonly Func<Portrait, Texture2D?>? _portraits;
    private readonly Func<(int Width, int Height)>? _windowSize;
    private readonly Func<string, int, int, WindowPosition?>? _savedWindowPosition;
    private readonly Action<string, int, int, float, float>? _windowMoved;
    private readonly InterfaceRefresh _refresh = new();
    private GraphicalUiElement? _root;
    private readonly List<ItemGrid> _grids = [];
    private Tooltip? _tooltip;
    private ItemGrid? _activeGrid;
    private Drag? _drag;
    private Press? _press;
    private WindowDrag? _windowDrag;
    private ContainerRuntime? _preview;

    /// <summary>Loads the project.</summary>
    /// <param name="game">The window.</param>
    /// <param name="files">The interface files, already mounted for Gum.</param>
    /// <param name="bindings">The names screens may use.</param>
    /// <param name="icons">The picture of an item.</param>
    /// <param name="script">Input that replaces the mouse and keyboard.</param>
    /// <param name="windowSize">The current window size in pixels, for remembered positions.</param>
    /// <param name="savedWindowPosition">Returns a remembered window position, or <see langword="null"/>.</param>
    /// <param name="windowMoved">Called after a window is dragged, with its new position.</param>
    /// <param name="portraits">The picture of a character.</param>
    public GumInterface(
        Microsoft.Xna.Framework.Game game,
        InterfaceFiles files,
        InterfaceBindings bindings,
        Func<AssetId, Texture2D?> icons,
        ScriptPlayer? script = null,
        Func<(int Width, int Height)>? windowSize = null,
        Func<string, int, int, WindowPosition?>? savedWindowPosition = null,
        Action<string, int, int, float, float>? windowMoved = null,
        Func<Portrait, Texture2D?>? portraits = null
    )
    {
        ArgumentNullException.ThrowIfNull(files);

        _bindings = bindings;
        _icons = icons;
        _windowSize = windowSize;
        _savedWindowPosition = savedWindowPosition;
        _windowMoved = windowMoved;
        _portraits = portraits;
        ProjectPath = files.ProjectPath;
        files.Mount();
        _project = GumService.Default.Initialize(game, files.ProjectPath)
            ?? throw new InvalidDataException("The interface project did not load: " + files.ProjectPath);
        if (script is not null)
        {
            FormsUtilities.SetCursor(new ScriptCursor(game.Window, script));
            FormsUtilities.SetKeyboard(new ScriptKeyboard(script));
        }

        GumService.Default.UseKeyboardDefaults();
    }

    /// <summary>Runs when any button or square is pressed.</summary>
    public Action? Clicked { get; set; }

    /// <summary>The <c>.gumj</c> file that was loaded.</summary>
    public string ProjectPath { get; }

    /// <summary>The name of the screen on display.</summary>
    public string ScreenName { get; private set; } = string.Empty;

    /// <summary>The picture of a character, or <see langword="null"/> when it cannot be drawn.</summary>
    /// <param name="portrait">The character.</param>
    public Texture2D? Picture(Portrait portrait) => _portraits?.Invoke(portrait);

    /// <summary>Whether the project has a screen with this name.</summary>
    public bool Has(string name) => _project.Screens.Any(candidate => candidate.Name == name);

    /// <summary>Replaces the current screen.</summary>
    /// <param name="name">The screen name in the project.</param>
    public void Show(string name)
    {
        var screen = _project.Screens.FirstOrDefault(candidate => candidate.Name == name)
            ?? throw new InvalidDataException($"The interface has no screen named '{name}'.");
        _root?.RemoveFromRoot();
        _refresh.Clear();
        _grids.Clear();
        _activeGrid = null;
        _drag = null;
        _press = null;
        _windowDrag = null;
        _preview = null;
        _root = screen.ToGraphicalUiElement();
        _root.AddToRoot();
        _tooltip?.Visual.RemoveFromRoot();
        _tooltip = new Tooltip();
        _tooltip.Visual.AddToRoot();
        ScreenName = name;
        foreach (var instance in screen.Instances)
        {
            Bind(screen, instance);
        }

        ApplySavedWindowPositions();
        Update();
    }

    private void ApplySavedWindowPositions()
    {
        if (_savedWindowPosition is null || _root is null)
        {
            return;
        }

        var (width, height) = CurrentWindowSize();
        foreach (var name in MovableWindows)
        {
            var element = _root.GetGraphicalUiElementByName(name);
            if (element is not null && _savedWindowPosition(name, width, height) is { } position)
            {
                element.X = position.X;
                element.Y = position.Y;
            }
        }
    }

    private (int Width, int Height) CurrentWindowSize() =>
        _windowSize?.Invoke()
        ?? ((int)MathF.Round(GraphicalUiElement.CanvasWidth), (int)MathF.Round(GraphicalUiElement.CanvasHeight));

    /// <summary>Pulls every bound value into its widget.</summary>
    public void Update()
    {
        _refresh.Run(_bindings.Version);

        UpdatePointer();
        ShowTooltip();
    }

    /// <summary>Recomputes every widget's bounds after the canvas size or scale changes.</summary>
    public void RefreshLayout() => _root?.UpdateLayout();

    /// <summary>Cycles the active item grid when more than one is open.</summary>
    /// <returns><see langword="true"/> when another grid became active.</returns>
    internal bool NextGrid()
    {
        var visible = VisibleGrids();
        if (visible.Count == 0)
        {
            return false;
        }

        var current = _activeGrid is null ? -1 : visible.IndexOf(_activeGrid);
        SetActiveGrid(visible[(current + 1) % visible.Count]);
        if (_activeGrid is { Model.HasSelection: false } active)
        {
            active.Select(0);
        }

        return true;
    }

    /// <summary>Moves the active grid's selection in a direction.</summary>
    /// <param name="direction">The direction to move.</param>
    /// <returns><see langword="true"/> when the selection moved.</returns>
    internal bool NavigateGrid(ItemGridDirection direction)
    {
        if (EnsureActiveGrid() is not { } grid)
        {
            return false;
        }

        var moved = grid.MoveSelection(direction);
        if (moved)
        {
            PlaceKeyboardPreview();
        }

        return moved;
    }

    /// <summary>Activates the selected cell, or drops the picked-up stack onto it.</summary>
    /// <param name="split">Whether a picked-up stack splits when dropped.</param>
    /// <returns><see langword="true"/> when the input was handled.</returns>
    internal bool ActivateGrid(bool split = false)
    {
        if (_drag is { Pointer: false })
        {
            return DropPicked(split);
        }

        if (EnsureActiveGrid() is not { Model: { HasSelection: true } model } grid)
        {
            return false;
        }

        grid.Activate(model.SelectedIndex);
        return true;
    }

    /// <summary>Runs the equip action of the selected cell.</summary>
    /// <returns><see langword="true"/> when the selected cell was handled.</returns>
    internal bool EquipGrid()
    {
        if (EnsureActiveGrid() is { Model: { HasSelection: true } model } grid)
        {
            return grid.Equip(model.SelectedIndex);
        }

        // With no square chosen by keys, the one under the pointer.
        var cursor = GumService.Default.Cursor;
        return GridAt(
                cursor.XRespectingGumZoomAndBounds(),
                cursor.YRespectingGumZoomAndBounds(),
                out var under,
                out var hit
            ) && under!.Equip(hit);
    }

    /// <summary>The square of a list under the pointer, or else the one chosen by keys, or -1.</summary>
    /// <param name="list">The list name of the grid.</param>
    public int ChosenCell(string list)
    {
        var cursor = GumService.Default.Cursor;
        if (
            GridAt(
                cursor.XRespectingGumZoomAndBounds(),
                cursor.YRespectingGumZoomAndBounds(),
                out var under,
                out var hit
            )
            && under!.Name == list
        )
        {
            return hit;
        }

        return ActiveGridName == list ? SelectedCell : -1;
    }

    /// <summary>Equips the selection, or splits a picked-up stack with the gamepad button.</summary>
    /// <returns><see langword="true"/> when the input was handled.</returns>
    internal bool EquipOrSplitGrid() => _drag is { Pointer: false } ? DropPicked(split: true) : EquipGrid();

    /// <summary>Picks up the selected non-empty cell for keyboard or gamepad moving.</summary>
    /// <returns><see langword="true"/> when a stack was picked up.</returns>
    internal bool BeginGridMove()
    {
        if (EnsureActiveGrid() is not { Model: { HasSelection: true } model } grid)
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

    /// <summary>Drops a picked-up stack onto the active grid's selected cell.</summary>
    /// <param name="split">Whether to split the stack.</param>
    /// <returns><see langword="true"/> when a picked-up stack was dropped.</returns>
    internal bool DropPicked(bool split)
    {
        if (
            _drag is not { Pointer: false } picked
            || EnsureActiveGrid() is not { Model: { HasSelection: true } model } target
        )
        {
            return false;
        }

        CompleteDrop(picked.Grid, picked.Index, target, model.SelectedIndex, split);
        return true;
    }

    /// <summary>Cancels a keyboard or gamepad move, if one is active.</summary>
    /// <returns><see langword="true"/> when a move was cancelled.</returns>
    internal bool CancelGrid()
    {
        if (_drag is not { Pointer: false } picked)
        {
            return false;
        }

        picked.Grid.CancelDrag();
        ClearDrag();
        return true;
    }

    /// <summary>The selected cell of the active grid, or -1 when nothing is selected.</summary>
    internal int SelectedCell => _activeGrid is { Model.HasSelection: true } grid ? grid.Model.SelectedIndex : -1;

    /// <summary>The list name of the active grid, or empty when none is active.</summary>
    internal string ActiveGridName => _activeGrid?.Name ?? string.Empty;

    /// <summary>Where the pointer was pressed this frame on the world, not on a widget, in window pixels.</summary>
    public static (int X, int Y)? WorldClick
    {
        get
        {
            var cursor = GumService.Default.Cursor;
            return cursor.PrimaryPush && cursor.VisualOver is null ? (cursor.X, cursor.Y) : null;
        }
    }

    private void UpdatePointer()
    {
        if (_tooltip is null)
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
            if (GridAt(x, y, out var grid, out var index) && grid is not null)
            {
                SetActiveGrid(grid);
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

    private bool TryStartWindowDrag(float x, float y)
    {
        if (_root is null)
        {
            return false;
        }

        foreach (var name in MovableWindows)
        {
            var title = Find(name + "Title");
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
        if (!drag.Moved || _windowMoved is null)
        {
            return;
        }

        var (width, height) = CurrentWindowSize();
        _windowMoved(drag.Name, width, height, drag.Element.X, drag.Element.Y);
    }

    private void CompletePointerRelease()
    {
        var cursor = GumService.Default.Cursor;
        var x = cursor.XRespectingGumZoomAndBounds();
        var y = cursor.YRespectingGumZoomAndBounds();

        if (_drag is { Pointer: true } drag)
        {
            if (
                GridAt(x, y, out var target, out var index)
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
                GridAt(x, y, out var target, out var index)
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

        SetActiveGrid(target);
        target.Select(to);
        source.Drop(new ItemGridDrop(source.Name, from, target.Name, to, split));
    }

    private void ShowPreview(ItemGrid source, int index)
    {
        RemovePreview();
        if (_root is null || source.SlotAt(index) is not { IsEmpty: false } slot)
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
            icon.Texture = _icons(id);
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
        _root.Children.Add(preview);
        _preview = preview;
    }

    private void PlaceKeyboardPreview()
    {
        if (_preview is null || _activeGrid is not { } grid)
        {
            return;
        }

        var index = grid.Model.SelectedIndex;
        if (grid.TryCellCenter(index, out var x, out var y))
        {
            PlacePreview(x, y);
        }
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

        _root?.Children.Remove(_preview);
        _preview = null;
    }

    private void ShowTooltip()
    {
        if (_tooltip is null)
        {
            return;
        }

        var cursor = GumService.Default.Cursor;
        var over = cursor.VisualOver;
        ItemGridTooltip? found = null;
        foreach (var grid in _grids)
        {
            found = grid.TooltipAt(over);
            if (found is not null)
            {
                break;
            }
        }

        if (found is { } tip)
        {
            var color =
                tip.Accent is { } tint ? new Color(tint.R, tint.G, tint.B, tint.A)
                : tip.Rarity == ItemRarity.Common ? new Color(255, 255, 255, 255)
                : ItemGrid.RarityColor(tip.Rarity);
            _tooltip.Show(
                tip.Text,
                color,
                (int)cursor.XRespectingGumZoomAndBounds(),
                (int)cursor.YRespectingGumZoomAndBounds()
            );
        }
        else if (HintAt(over) is { } hint)
        {
            _tooltip.Show(
                hint,
                null,
                (int)cursor.XRespectingGumZoomAndBounds(),
                (int)cursor.YRespectingGumZoomAndBounds()
            );
        }
        else
        {
            _tooltip.Show(
                null,
                null,
                (int)cursor.XRespectingGumZoomAndBounds(),
                (int)cursor.YRespectingGumZoomAndBounds()
            );
        }
    }

    private readonly Dictionary<GraphicalUiElement, string> _hints = [];

    // The hint of the list row under the pointer; a row's text is a child of its button.
    private string? HintAt(IRenderableIpso? over)
    {
        for (var at = over as GraphicalUiElement; at is not null; at = at.Parent)
        {
            if (_hints.TryGetValue(at, out var hint))
            {
                return hint;
            }
        }

        return null;
    }

    private bool GridAt(float x, float y, out ItemGrid? grid, out int index)
    {
        for (var at = _grids.Count - 1; at >= 0; at--)
        {
            var candidate = _grids[at];
            if (candidate.TryHit(x, y, out index))
            {
                grid = candidate;
                return true;
            }
        }

        grid = null;
        index = -1;
        return false;
    }

    private List<ItemGrid> VisibleGrids() =>
        [.. _grids.Where(grid => grid.IsVisible && grid.Entries.Any(entry => entry.Slot is not null))];

    private ItemGrid? EnsureActiveGrid()
    {
        if (_activeGrid is { IsVisible: true } active)
        {
            return active;
        }

        SetActiveGrid(VisibleGrids().FirstOrDefault());
        return _activeGrid;
    }

    private void SetActiveGrid(ItemGrid? grid)
    {
        if (ReferenceEquals(_activeGrid, grid))
        {
            return;
        }

        _activeGrid = grid;
        foreach (var other in _grids)
        {
            if (!ReferenceEquals(other, grid))
            {
                other.Select(-1);
            }
        }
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

    /// <summary>The text box of one instance name.</summary>
    /// <param name="name">The instance name.</param>
    public TextBox TextBox(string name) => Control<TextBox>(name);

    /// <summary>The password box of one instance name.</summary>
    /// <param name="name">The instance name.</param>
    public PasswordBox PasswordBox(string name) => Control<PasswordBox>(name);

    /// <summary>Whether the pointer is over a widget, so the world should ignore it.</summary>
    public static bool HasKeyboardFocus => InteractiveGue.CurrentInputReceiver is not null;

    /// <summary>Finds an authored widget by name even while it or a parent is currently hidden.</summary>
    /// <param name="name">The instance name.</param>
    /// <returns>The widget, or <see langword="null"/> when the screen does not define it.</returns>
    public GraphicalUiElement? ElementOrNull(string name) => _root?.GetGraphicalUiElementByName(name);

    /// <summary>The widget of one instance name, or one row of a list in it.</summary>
    /// <param name="name">The instance name.</param>
    /// <param name="index">The row, or <see langword="null"/> for the widget itself.</param>
    /// <returns>The widget, or <see langword="null"/> when it is not on screen.</returns>
    public GraphicalUiElement? Find(string name, int? index = null)
    {
        var element = _root?.GetGraphicalUiElementByName(name);
        if (element is not null && index is { } row)
        {
            element = row >= 0 && row < element.Children.Count ? element.Children[row] : null;
        }

        for (var at = element; at is not null; at = at.Parent)
        {
            if (!at.Visible)
            {
                return null;
            }
        }

        return element;
    }

    /// <summary>
    /// The text of a label or button, or of everything in a container, or <see langword="null"/> when it is
    /// not on screen.
    /// </summary>
    /// <param name="name">The instance name.</param>
    public string? TextOf(string name) =>
        name == "Tooltip"
            ? _tooltip is { Visual.Visible: true } shown
                ? TextIn(shown.Visual)
                : null
            : Find(name) is { } element
                ? TextIn(element)
                : null;

    private static string TextIn(GraphicalUiElement element) =>
        element is TextRuntime runtime ? runtime.Text ?? string.Empty
        : element is InteractiveGue { FormsControlAsObject: var control }
        && control switch
        {
            Label label => label.Text,
            TextBox box => box.Text,
            Button button => button.Text,
            _ => null,
        }
            is { } text
            ? text
        : string.Join('\n', (element.Children ?? []).OfType<GraphicalUiElement>().Where(c => c.Visible).Select(TextIn));

    private T Control<T>(string name)
        where T : FrameworkElement =>
        _root?.FindFormsControl<T>(name)
        ?? throw new InvalidDataException($"Screen '{ScreenName}' needs a {typeof(T).Name} named '{name}'.");

    private void Bind(ScreenSave screen, InstanceSave instance)
    {
        string? Read(string variable)
        {
            if (screen.DefaultState!.GetValue($"{instance.Name}.{variable}") is not string { Length: > 0 } name)
            {
                return null;
            }

            return _bindings.Knows(variable, name)
                ? name
                : throw new InvalidDataException($"{screen.Name}.{instance.Name}: unknown {variable} '{name}'.");
        }

        if (Read("ValueName") is { } value)
        {
            if (_bindings.TryGetPercent(value, out var percent))
            {
                var bar = Control<ProgressBar>(instance.Name);
                _refresh.AddPercent(percent, next => bar.Value = next);
            }
            else if (_bindings.TryGetValue(value, out var text))
            {
                var element = Element(instance.Name);
                if (element is InteractiveGue { FormsControlAsObject: Button button })
                {
                    _refresh.AddText(text, next => button.Text = next);
                }
                else if (element is InteractiveGue { FormsControlAsObject: TextBoxBase box })
                {
                    _refresh.AddText(text, next => box.SetPlaceholderNoTranslate(next));
                }
                else
                {
                    var label = Control<Label>(instance.Name);
                    _refresh.AddText(text, next => label.Text = next);
                }
            }
        }

        if (Read("ActionName") is { } action && _bindings.TryGetAction(action, out var run))
        {
            Control<Button>(instance.Name).Click += (_, _) =>
            {
                Clicked?.Invoke();
                run();
                _bindings.Changed();
            };
        }

        if (Read("VisibleName") is { } flag && _bindings.TryGetFlag(flag, out var visible))
        {
            var element = Element(instance.Name);
            _refresh.AddVisible(visible, next => element.Visible = next);
        }

        if (Read("ListName") is { } list)
        {
            BindList(screen, instance, Element(instance.Name), list);
        }
    }

    private GraphicalUiElement Element(string name) =>
        _root?.GetGraphicalUiElementByName(name)
        ?? throw new InvalidDataException($"Screen '{ScreenName}' has no element named '{name}'.");

    private void BindList(ScreenSave screen, InstanceSave instance, GraphicalUiElement container, string list)
    {
        var style = ReadGridStyle(screen, instance);
        var gridTemplate = _project.Components.FirstOrDefault(candidate => candidate.Name == style.CellComponent)
            ?? throw new InvalidDataException(
                $"Screen '{ScreenName}' list '{list}' needs the component '{style.CellComponent}'."
            );
        var buttonTemplate = _project.Components.FirstOrDefault(candidate => candidate.Name == ButtonComponent)
            ?? throw new InvalidDataException($"The interface needs the component '{ButtonComponent}' for lists.");

        var buttons = new List<(Button Button, Action[] Click, SpriteRuntime[] Face)>();
        _bindings.GridDrops.TryGetValue(list, out var drop);
        _bindings.GridWaiting.TryGetValue(list, out var waiting);
        // The grid places its cells absolutely. A plain button list stacks its rows, downwards unless
        // the screen file asked for another stack.
        var listLayout =
            container.ChildrenLayout == ChildrenLayout.Regular
                ? ChildrenLayout.TopToBottomStack
                : container.ChildrenLayout;
        var listWraps = container.WrapsChildren;
        if (container.StackSpacing == 0)
        {
            container.StackSpacing = 2;
        }

        var grid = new ItemGrid(
            container,
            list,
            style,
            () => gridTemplate.ToGraphicalUiElement(),
            _icons,
            () => Clicked?.Invoke(),
            drop,
            waiting
        );
        _grids.Add(grid);

        var bars = new List<(GraphicalUiElement Visual, ProgressBar Bar, Label Text)>();
        _refresh.Add(() =>
        {
            var entries = _bindings.Lists[list]();
            if (bars.Count > 0 || entries.Any(entry => entry.Bar is not null))
            {
                ShowBars(container, bars, entries);
                return;
            }

            if (entries.Any(entry => entry.Slot is not null))
            {
                foreach (var (button, _, _) in buttons)
                {
                    button.IsVisible = false;
                }

                grid.Show(entries);
                return;
            }

            grid.Show([]);
            var layout = ComputeButtonListLayout(
                container.AbsoluteWidth,
                container.AbsoluteHeight,
                container.StackSpacing,
                entries.Count,
                listLayout,
                listWraps,
                entries.Any(entry => entry.Portrait is not null) ? PortraitRowHeight : PreferredRowHeight
            );
            if (container.ChildrenLayout != layout.Layout)
            {
                container.ChildrenLayout = layout.Layout;
            }

            if (container.WrapsChildren != layout.Wraps)
            {
                container.WrapsChildren = layout.Wraps;
            }

            while (buttons.Count < entries.Count)
            {
                var visual = buttonTemplate.ToGraphicalUiElement();
                var button = (Button)((InteractiveGue)visual).FormsControlAsObject!;
                visual.WidthUnits = DimensionUnitType.Absolute;
                visual.HeightUnits = DimensionUnitType.Absolute;
                var click = new Action[1];
                button.Click += (_, _) =>
                {
                    Clicked?.Invoke();
                    click[0]?.Invoke();
                    _bindings.Changed();
                };
                container.Children.Add(visual);
                buttons.Add((button, click, new SpriteRuntime[1]));
            }

            // Rows are reused: rebuilding them every frame would lose the click in progress.
            for (var index = 0; index < buttons.Count; index++)
            {
                var (button, click, face) = buttons[index];
                var visible = index < layout.VisibleCount;
                button.IsVisible = visible;
                if (visible)
                {
                    button.Visual.Width = layout.RowWidth;
                    button.Visual.Height = layout.RowHeight;
                    button.Text = entries[index].Text;
                    click[0] = entries[index].Activate;
                    if (entries[index].Hint is { } hint)
                    {
                        _hints[button.Visual] = hint;
                    }
                    else
                    {
                        _hints.Remove(button.Visual);
                    }

                    ShowFace(button, face, entries[index].Portrait, layout.RowHeight);
                }
            }
        });
    }

    private void ShowFace(Button button, SpriteRuntime[] face, Portrait? portrait, float rowHeight)
    {
        var picture = portrait is null ? null : Picture(portrait);
        if (face[0] is not { } sprite)
        {
            if (picture is null)
            {
                return;
            }

            face[0] = sprite = new SpriteRuntime
            {
                Name = "Portrait",
                WidthUnits = DimensionUnitType.Absolute,
                HeightUnits = DimensionUnitType.Absolute,
                TextureAddress = TextureAddress.EntireTexture,
            };
            sprite.XUnits = Gum.Converters.GeneralUnitType.PixelsFromSmall;
            sprite.XOrigin = HorizontalAlignment.Left;
            sprite.YUnits = Gum.Converters.GeneralUnitType.PixelsFromMiddle;
            sprite.YOrigin = VerticalAlignment.Center;
            sprite.X = 4;
            button.Visual.Children.Add(sprite);
        }

        sprite.Visible = picture is not null;
        sprite.Width = sprite.Height = rowHeight - 2;
        sprite.Texture = picture;
    }

    /// <summary>Shows each row as the game's progress bar with its text over it.</summary>
    private void ShowBars(
        GraphicalUiElement container,
        List<(GraphicalUiElement Visual, ProgressBar Bar, Label Text)> bars,
        IReadOnlyList<ListEntry> entries
    )
    {
        while (bars.Count < entries.Count)
        {
            var visual = Template("Controls/ProgressBar");
            var text = Template("Controls/Label");
            visual.WidthUnits = DimensionUnitType.Absolute;
            visual.Height = 20;
            visual.HeightUnits = DimensionUnitType.Absolute;
            text.X = 8;
            text.Y = 1;
            visual.Children.Add(text);
            container.Children.Add(visual);
            bars.Add(
                (
                    visual,
                    (ProgressBar)((InteractiveGue)visual).FormsControlAsObject!,
                    (Label)((InteractiveGue)text).FormsControlAsObject!
                )
            );
        }

        for (var index = 0; index < bars.Count; index++)
        {
            var (visual, bar, text) = bars[index];
            visual.Visible = index < entries.Count;
            // One bar fills the list; a list that wraps pairs more of them so a game with several stays compact.
            visual.Width =
                entries.Count > 1 && container.WrapsChildren
                    ? (container.AbsoluteWidth - container.StackSpacing) / 2
                    : container.AbsoluteWidth;
            if (index < entries.Count && entries[index].Bar is { } fill)
            {
                text.Text = entries[index].Text;
                bar.Value = fill.Percent;
                var indicator = visual.GetGraphicalUiElementByName("IndicatorInstance");
                indicator?.SetProperty("Red", (int)fill.Color.R);
                indicator?.SetProperty("Green", (int)fill.Color.G);
                indicator?.SetProperty("Blue", (int)fill.Color.B);
            }
        }
    }

    private GraphicalUiElement Template(string component) =>
        _project.Components.FirstOrDefault(candidate => candidate.Name == component)?.ToGraphicalUiElement()
        ?? throw new InvalidDataException($"The interface needs the component '{component}' for bar lists.");

    private static ItemGridStyle ReadGridStyle(ScreenSave screen, InstanceSave instance)
    {
        var style = ItemGridStyle.Default;
        if (ReadString(screen, instance, "CellComponent") is { Length: > 0 } component)
        {
            style = style with { CellComponent = component };
        }

        if (ReadInt(screen, instance, "CellWidth") is { } width && width > 0)
        {
            style = style with { CellWidth = width };
        }

        if (ReadInt(screen, instance, "CellHeight") is { } height && height > 0)
        {
            style = style with { CellHeight = height };
        }

        if (ReadInt(screen, instance, "CellGap") is { } gap && gap >= 0)
        {
            style = style with { Gap = gap };
        }

        return style;
    }

    private static string? ReadString(ScreenSave screen, InstanceSave instance, string variable) =>
        screen.DefaultState?.GetValue($"{instance.Name}.{variable}") as string;

    private static int? ReadInt(ScreenSave screen, InstanceSave instance, string variable) =>
        screen.DefaultState?.GetValue($"{instance.Name}.{variable}") switch
        {
            int value => value,
            float value => (int)MathF.Round(value),
            double value => (int)Math.Round(value),
            string value when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) =>
                parsed,
            _ => null,
        };

    /// <summary>Computes bounded row dimensions and column count so a button list never overflows its container.</summary>
    /// <param name="containerWidth">The list container width in interface units.</param>
    /// <param name="containerHeight">The list container height in interface units.</param>
    /// <param name="spacing">The stack spacing between rows and columns.</param>
    /// <param name="count">The number of entries in the list.</param>
    /// <param name="defaultLayout">The container's configured layout.</param>
    /// <param name="defaultWraps">Whether the container wraps by default.</param>
    /// <param name="preferredHeight">The row height when the list has room for it.</param>
    /// <returns>The bounded layout for the button rows.</returns>
    public static ButtonListLayout ComputeButtonListLayout(
        float containerWidth,
        float containerHeight,
        float spacing,
        int count,
        ChildrenLayout defaultLayout = ChildrenLayout.TopToBottomStack,
        bool defaultWraps = false,
        float preferredHeight = PreferredRowHeight
    )
    {
        const float MinimumHeight = 20f;
        var gap = Math.Max(0f, spacing);
        var width = Math.Max(0f, containerWidth);

        if (count <= 0 || containerHeight <= 0f || defaultLayout != ChildrenLayout.TopToBottomStack)
        {
            return new ButtonListLayout(width, preferredHeight, 1, count, defaultLayout, defaultWraps);
        }

        var totalAtPreferred = (count * preferredHeight) + ((count - 1) * gap);
        if (totalAtPreferred <= containerHeight)
        {
            return new ButtonListLayout(width, preferredHeight, 1, count, defaultLayout, defaultWraps);
        }

        var totalAtMinimum = (count * MinimumHeight) + ((count - 1) * gap);
        if (totalAtMinimum <= containerHeight)
        {
            var fitted = MathF.Floor((containerHeight - ((count - 1) * gap)) / count);
            return new ButtonListLayout(width, Math.Max(MinimumHeight, fitted), 1, count, defaultLayout, defaultWraps);
        }

        var rowsThatFit = Math.Max(1, (int)MathF.Floor((containerHeight + gap) / (MinimumHeight + gap)));
        // A strip one row high, such as tabs, shares its width among all its rows.
        if (rowsThatFit == 1 && count > 1 && (width - ((count - 1) * gap)) / count >= 56f)
        {
            return new ButtonListLayout(
                MathF.Floor((width - ((count - 1) * gap)) / count),
                Math.Clamp(containerHeight, MinimumHeight, preferredHeight),
                count,
                count,
                ChildrenLayout.LeftToRightStack,
                Wraps: false
            );
        }

        if (width >= 200f)
        {
            var columns = 2;
            var rowsNeeded = Math.Min(rowsThatFit, (count + columns - 1) / columns);
            var rowWidth = MathF.Floor((width - gap) / columns);
            var rowHeight = Math.Clamp(
                MathF.Floor((containerHeight - ((rowsNeeded - 1) * gap)) / rowsNeeded),
                MinimumHeight,
                preferredHeight
            );
            var visible = Math.Min(count, columns * rowsThatFit);
            return new ButtonListLayout(
                rowWidth,
                rowHeight,
                columns,
                visible,
                ChildrenLayout.LeftToRightStack,
                Wraps: true
            );
        }

        return new ButtonListLayout(width, MinimumHeight, 1, Math.Min(count, rowsThatFit), defaultLayout, defaultWraps);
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
