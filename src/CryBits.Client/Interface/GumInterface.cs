using CryBits.Client.Script;
using CryBits.Client.Settings;
using CryBits.Core.Ids;
using Gum;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Managers;
using Gum.Wireframe;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.Interface;

/// <summary>Shows the screens of a Gum project and keeps their named widgets up to date.</summary>
public sealed class GumInterface
{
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
        Loader = new GumScreenLoader(game, files, script, windowSize, savedWindowPosition, windowMoved, portraits);
        Binder = new GumScreenBinder(this, bindings, icons);
        Focus = new GumFocus(this);
        DragDrop = new GumDragDrop(this);
        Tips = new GumTips(this);
    }

    internal GumScreenLoader Loader { get; }
    internal GumScreenBinder Binder { get; }
    internal GumFocus Focus { get; }
    internal GumDragDrop DragDrop { get; }
    internal GumTips Tips { get; }

    /// <summary>Runs when any button or square is pressed.</summary>
    public Action? Clicked { get; set; }

    /// <summary>The <c>.gumj</c> file that was loaded.</summary>
    public string ProjectPath => Loader.ProjectPath;

    /// <summary>The name of the screen on display.</summary>
    public string ScreenName => Loader.ScreenName;

    /// <summary>The picture of a character, or <see langword="null"/> when it cannot be drawn.</summary>
    /// <param name="portrait">The character.</param>
    public Texture2D? Picture(Portrait portrait) => Loader.Picture(portrait);

    /// <summary>Whether the project has a screen with this name.</summary>
    public bool Has(string name) => Loader.Has(name);

    /// <summary>Replaces the current screen.</summary>
    /// <param name="name">The screen name in the project.</param>
    public void Show(string name)
    {
        var screen = Loader.Open(name);
        Binder.Clear();
        Focus.Reset();
        DragDrop.Reset();
        Tips.Reset();
        Binder.BindScreen(screen);
        Loader.ApplySavedWindowPositions();
        Update();
    }

    /// <summary>Pulls every bound value into its widget.</summary>
    public void Update()
    {
        Binder.Update();
        DragDrop.UpdatePointer();
        Tips.Show();
    }

    /// <summary>Recomputes every widget's bounds after the canvas size or scale changes.</summary>
    public void RefreshLayout() => Loader.RefreshLayout();

    /// <summary>Cycles the active item grid when more than one is open.</summary>
    /// <returns><see langword="true"/> when another grid became active.</returns>
    internal bool NextGrid() => Focus.NextGrid();

    /// <summary>Moves the active grid's selection in a direction.</summary>
    /// <param name="direction">The direction to move.</param>
    /// <returns><see langword="true"/> when the selection moved.</returns>
    internal bool NavigateGrid(ItemGridDirection direction) => Focus.NavigateGrid(direction);

    /// <summary>Activates the selected cell, or drops the picked-up stack onto it.</summary>
    /// <param name="split">Whether a picked-up stack splits when dropped.</param>
    /// <returns><see langword="true"/> when the input was handled.</returns>
    internal bool ActivateGrid(bool split = false) =>
        DragDrop.HasKeyboardPick ? DragDrop.DropPicked(split) : Focus.ActivateSelected();

    /// <summary>Runs the equip action of the selected cell.</summary>
    /// <returns><see langword="true"/> when the selected cell was handled.</returns>
    internal bool EquipGrid() => Focus.EquipSelected();

    /// <summary>The square of a list under the pointer, or else the one chosen by keys, or -1.</summary>
    /// <param name="list">The list name of the grid.</param>
    public int ChosenCell(string list) => Focus.ChosenCell(list);

    /// <summary>Equips the selection, or splits a picked-up stack with the gamepad button.</summary>
    /// <returns><see langword="true"/> when the input was handled.</returns>
    internal bool EquipOrSplitGrid() =>
        DragDrop.HasKeyboardPick ? DragDrop.DropPicked(split: true) : Focus.EquipSelected();

    /// <summary>Picks up the selected non-empty cell for keyboard or gamepad moving.</summary>
    /// <returns><see langword="true"/> when a stack was picked up.</returns>
    internal bool BeginGridMove() => DragDrop.BeginKeyboardPick();

    /// <summary>Drops a picked-up stack onto the active grid's selected cell.</summary>
    /// <param name="split">Whether to split the stack.</param>
    /// <returns><see langword="true"/> when a picked-up stack was dropped.</returns>
    internal bool DropPicked(bool split) => DragDrop.DropPicked(split);

    /// <summary>Cancels a keyboard or gamepad move, if one is active.</summary>
    /// <returns><see langword="true"/> when a move was cancelled.</returns>
    internal bool CancelGrid() => DragDrop.CancelKeyboardPick();

    /// <summary>The selected cell of the active grid, or -1 when nothing is selected.</summary>
    internal int SelectedCell => Focus.SelectedCell;

    /// <summary>The list name of the active grid, or empty when none is active.</summary>
    internal string ActiveGridName => Focus.ActiveGridName;

    /// <summary>Where the pointer was pressed this frame on the world, not on a widget, in window pixels.</summary>
    public static (int X, int Y)? WorldClick
    {
        get
        {
            var cursor = GumService.Default.Cursor;
            return cursor.PrimaryPush && cursor.VisualOver is null ? (cursor.X, cursor.Y) : null;
        }
    }

    /// <summary>Like <see cref="WorldClick"/>, for the secondary button.</summary>
    public static (int X, int Y)? WorldSecondaryClick
    {
        get
        {
            var cursor = GumService.Default.Cursor;
            return cursor.SecondaryPush && cursor.VisualOver is null ? (cursor.X, cursor.Y) : null;
        }
    }

    /// <summary>Where the pointer is, in interface units, or <see langword="null"/> before the interface runs.</summary>
    public static (float X, float Y)? Pointer =>
        GumService.Default.Cursor is { } cursor
            ? (cursor.XRespectingGumZoomAndBounds(), cursor.YRespectingGumZoomAndBounds())
            : null;

    /// <summary>The text box of one instance name.</summary>
    /// <param name="name">The instance name.</param>
    public TextBox TextBox(string name) => Loader.TextBox(name);

    /// <summary>The password box of one instance name.</summary>
    /// <param name="name">The instance name.</param>
    public PasswordBox PasswordBox(string name) => Loader.PasswordBox(name);

    /// <summary>Whether the pointer is over a widget, so the world should ignore it.</summary>
    public static bool HasKeyboardFocus => InteractiveGue.CurrentInputReceiver is not null;

    /// <summary>Finds an authored widget by name even while it or a parent is currently hidden.</summary>
    /// <param name="name">The instance name.</param>
    /// <returns>The widget, or <see langword="null"/> when the screen does not define it.</returns>
    public GraphicalUiElement? ElementOrNull(string name) => Loader.ElementOrNull(name);

    /// <summary>The widget of one instance name, or one row of a list in it.</summary>
    /// <param name="name">The instance name.</param>
    /// <param name="index">The row, or <see langword="null"/> for the widget itself.</param>
    /// <returns>The widget, or <see langword="null"/> when it is not on screen.</returns>
    public GraphicalUiElement? Find(string name, int? index = null) => Loader.Find(name, index);

    /// <summary>
    /// The text of a label or button, or of everything in a container, or <see langword="null"/> when it is
    /// not on screen.
    /// </summary>
    /// <param name="name">The instance name.</param>
    public string? TextOf(string name) =>
        name == "Tooltip" ? Tips.Text()
        : Loader.Find(name) is { } element ? GumScreenLoader.TextIn(element)
        : null;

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
        float preferredHeight = 28f
    ) =>
        GumScreenBinder.ComputeButtonListLayout(
            containerWidth,
            containerHeight,
            spacing,
            count,
            defaultLayout,
            defaultWraps,
            preferredHeight
        );

    /// <summary>What is visible on the current screen.</summary>
    /// <param name="scale">Window pixels per interface unit.</param>
    /// <returns>The top widgets, in drawing order.</returns>
    public IReadOnlyList<UiNode> Inspect(int scale)
    {
        if (Loader.Root is not { } root)
        {
            return [];
        }

        var top = root.Children is { Count: > 0 } children
            ? children.OfType<GraphicalUiElement>()
            : root.ContainedElements.Where(static element => element.Parent is null);
        var nodes = new List<UiNode>();
        foreach (var element in top)
        {
            Inspect(element, element.Name ?? string.Empty, scale, nodes);
        }

        if (Tips.Tooltip is { Visual.Visible: true } tip && GumScreenLoader.TextIn(tip.Visual) is { Length: > 0 } shown)
        {
            nodes.Add(Node(tip.Visual, "Tooltip", "Tooltip", shown, scale) with { Kind = UiNode.Group });
        }

        return nodes;
    }

    private void Inspect(GraphicalUiElement element, string name, int scale, List<UiNode> into)
    {
        if (!element.Visible || ReferenceEquals(element, Tips.Tooltip?.Visual))
        {
            return;
        }

        var control = (element as InteractiveGue)?.FormsControlAsObject;
        if (control is Button or Gum.Forms.Controls.TextBox or Gum.Forms.Controls.PasswordBox or Label or ProgressBar)
        {
            var text = control switch
            {
                PasswordBox secret => new string('*', secret.Password?.Length ?? 0),
                ProgressBar bar => $"{bar.Value:0}%",
                _ => Binder.Grids.Select(grid => grid.Describe(element)).FirstOrDefault(static d => d is not null)
                    ?? GumScreenLoader.TextIn(element),
            };
            var widget = (FrameworkElement)control;
            into.Add(
                Node(element, name, control.GetType().Name, text, scale) with
                {
                    Enabled = widget.IsEnabled,
                    Focused = widget.IsFocused,
                }
            );
            return;
        }

        if (element is TextRuntime runtime)
        {
            into.Add(Node(element, name, "Text", runtime.Text ?? string.Empty, scale));
            return;
        }

        var inside = new List<UiNode>();
        var index = 0;
        foreach (var child in (element.Children ?? []).OfType<GraphicalUiElement>())
        {
            // Rows and cells have no name of their own; commands address them through their list.
            Inspect(
                child,
                string.IsNullOrEmpty(child.Name) || Binder.Grids.Any(g => g.Describe(child) is not null)
                    ? $"{name}:{index}"
                    : child.Name,
                scale,
                inside
            );
            index++;
        }

        if (name.EndsWith("Back", StringComparison.Ordinal) && inside.Count == 0)
        {
            into.Add(Node(element, name, UiNode.Backdrop, string.Empty, scale));
        }
        else if (inside.Count > 0)
        {
            into.Add(Node(element, name, UiNode.Group, string.Empty, scale) with { Children = inside });
        }
    }

    private static UiNode Node(GraphicalUiElement element, string name, string kind, string text, int scale) =>
        new(
            name,
            kind,
            text,
            (int)(element.AbsoluteLeft * scale),
            (int)(element.AbsoluteTop * scale),
            (int)(element.AbsoluteWidth * scale),
            (int)(element.AbsoluteHeight * scale)
        );
}
