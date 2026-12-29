using System.Globalization;
using CryBits.Core.Ids;
using Gum;
using Gum.DataTypes;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Managers;
using Gum.Wireframe;
using Microsoft.Xna.Framework.Graphics;
using RenderingLibrary.Graphics;

namespace CryBits.Client.Interface;

/// <summary>Binds screen-file values, flags, actions and lists to the named widgets of a screen.</summary>
internal sealed class GumScreenBinder
{
    private const string ButtonComponent = "Controls/ButtonStandard";
    private const float PreferredRowHeight = 28f;
    private const float PortraitRowHeight = 42f;

    private readonly GumInterface _view;
    private readonly InterfaceBindings _bindings;
    private readonly Func<AssetId, Texture2D?> _icons;
    private readonly InterfaceRefresh _refresh = new();
    private readonly List<ItemGrid> _grids = [];

    public GumScreenBinder(GumInterface view, InterfaceBindings bindings, Func<AssetId, Texture2D?> icons)
    {
        _view = view;
        _bindings = bindings;
        _icons = icons;
    }

    internal IReadOnlyList<ItemGrid> Grids => _grids;

    internal void Clear()
    {
        _refresh.Clear();
        _grids.Clear();
    }

    internal void Update() => _refresh.Run(_bindings.Version);

    internal Texture2D? Icon(AssetId id) => _icons(id);

    internal bool GridAt(float x, float y, out ItemGrid? grid, out int index)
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

    internal void BindScreen(ScreenSave screen)
    {
        foreach (var instance in screen.Instances)
        {
            Bind(screen, instance);
        }
    }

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
                var bar = _view.Loader.Control<ProgressBar>(instance.Name);
                _refresh.AddPercent(percent, next => bar.Value = next);
            }
            else if (_bindings.TryGetValue(value, out var text))
            {
                var element = _view.Loader.Element(instance.Name);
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
                    var label = _view.Loader.Control<Label>(instance.Name);
                    _refresh.AddText(text, next => label.Text = next);
                }
            }
        }

        if (Read("ActionName") is { } action && _bindings.TryGetAction(action, out var run))
        {
            _view.Loader.Control<Button>(instance.Name).Click += (_, _) =>
            {
                _view.Clicked?.Invoke();
                run();
                _bindings.Changed();
            };
        }

        if (Read("VisibleName") is { } flag && _bindings.TryGetFlag(flag, out var visible))
        {
            var element = _view.Loader.Element(instance.Name);
            _refresh.AddVisible(visible, next => element.Visible = next);
        }

        if (Read("ListName") is { } list)
        {
            BindList(screen, instance, _view.Loader.Element(instance.Name), list);
        }
    }

    private void BindList(ScreenSave screen, InstanceSave instance, GraphicalUiElement container, string list)
    {
        var style = ReadGridStyle(screen, instance);
        var gridTemplate = _view.Loader.Project.Components.FirstOrDefault(candidate =>
            candidate.Name == style.CellComponent
        )
            ?? throw new InvalidDataException(
                $"Screen '{_view.Loader.ScreenName}' list '{list}' needs the component '{style.CellComponent}'."
            );
        var buttonTemplate = _view.Loader.Project.Components.FirstOrDefault(candidate =>
            candidate.Name == ButtonComponent
        ) ?? throw new InvalidDataException($"The interface needs the component '{ButtonComponent}' for lists.");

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
            () => _view.Clicked?.Invoke(),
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
                    _view.Clicked?.Invoke();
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
                    _view.Tips.SetHint(button.Visual, entries[index].Hint);
                    ShowFace(button, face, entries[index].Portrait, layout.RowHeight);
                }
            }
        });
    }

    private void ShowFace(Button button, SpriteRuntime[] face, Portrait? portrait, float rowHeight)
    {
        var picture = portrait is null ? null : _view.Picture(portrait);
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
        _view.Loader.Project.Components.FirstOrDefault(candidate => candidate.Name == component)?.ToGraphicalUiElement()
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
    internal static ButtonListLayout ComputeButtonListLayout(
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
}
