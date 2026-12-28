using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace CryBits.Editor.Panels.Graph;

/// <summary>A way out of a node that a link is being drawn from.</summary>
public readonly record struct GraphPortRef(string Node, int Port);

/// <summary>A link the maker asked for.</summary>
/// <param name="From">Where it starts.</param>
/// <param name="Target">The node it should lead to, or <see langword="null"/> when dropped on empty space.</param>
/// <param name="At">The point in the graph where it was dropped.</param>
public readonly record struct GraphLinkRequest(GraphPortRef From, string? Target, Point At);

/// <summary>
/// Boxes joined by links, with zoom, scroll and dragging. It draws what it is given and reports what the
/// maker asks for; it changes nothing itself.
/// </summary>
public sealed class GraphView : Panel
{
    /// <summary>The smallest zoom.</summary>
    public const double MinZoom = 0.1;

    /// <summary>The largest zoom.</summary>
    public const double MaxZoom = 1.5;

    private const double DragThreshold = 4;

    // The theme's panel border is as dark as the canvas, so a box would have no edge.
    private static readonly IBrush Edge = new SolidColorBrush(Color.FromRgb(0x4a, 0x4a, 0x4a));

    private readonly Canvas _world = new() { RenderTransformOrigin = RelativePoint.TopLeft };
    private readonly LinkLayer _links = new() { IsHitTestVisible = false };
    private readonly Dictionary<string, (GraphNode Node, Control Box)> _boxes = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, Point> _places = [with(StringComparer.Ordinal)];
    private Vector _offset = new(24, 24);
    private Point _pressedAt;
    private Point _from;
    private Hit? _pressed;
    private bool _panning;
    private bool _dragged;

    /// <summary>Creates an empty graph.</summary>
    public GraphView()
    {
        ClipToBounds = true;
        Focusable = true;
        Background = Brushes.Transparent;
        _world.Children.Add(_links);
        Children.Add(_world);
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, OnWheel);
        AddHandler(PointerTouchPadGestureMagnifyEvent, OnMagnify);
        AddHandler(KeyDownEvent, OnKey);
        AddHandler(GotFocusEvent, OnChildFocused);
        Apply();
    }

    /// <summary>Raised when a node is picked, or <see langword="null"/> when the empty space is.</summary>
    public event Action<string?>? NodeSelected;

    /// <summary>Raised when the maker joins a port to a node or to empty space.</summary>
    public event Action<GraphLinkRequest>? LinkRequested;

    /// <summary>Raised when a node was moved and left in its new place.</summary>
    public event Action<string, Point>? NodeMoved;

    /// <summary>Raised when the maker asks a node for one more way out.</summary>
    public event Action<string>? PortRequested;

    /// <summary>Raised when a link starts or stops waiting for its target.</summary>
    public event Action? ArmedChanged;

    /// <summary>Raised when the zoom changed.</summary>
    public event Action? ZoomChanged;

    /// <summary>Whether links can be drawn.</summary>
    public bool CanLink { get; init; } = true;

    /// <summary>The current zoom; 1 is full size.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>The port waiting for a click on its target.</summary>
    public GraphPortRef? Armed { get; private set; }

    /// <summary>The selected node.</summary>
    public string? Selected
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            var before = field;
            field = value;
            Outline(before);
            Outline(value);
            _links.Selected = value;
            _links.InvalidateVisual();
        }
    }

    /// <summary>Draws the nodes at their places. Boxes that did not change are kept.</summary>
    public void Show(IReadOnlyList<GraphNode> nodes, IReadOnlyDictionary<string, Point> places)
    {
        var wanted = nodes.Select(static node => node.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _boxes.Keys.Where(id => !wanted.Contains(id)).ToArray())
        {
            _world.Children.Remove(_boxes[id].Box);
            _boxes.Remove(id);
            _places.Remove(id);
        }

        foreach (var node in nodes)
        {
            if (!_boxes.TryGetValue(node.Id, out var drawn) || !drawn.Node.SameAs(node))
            {
                if (drawn.Box is not null)
                {
                    _world.Children.Remove(drawn.Box);
                }

                drawn = (node, Box(node));
                _boxes[node.Id] = drawn;
                _world.Children.Add(drawn.Box);
            }

            var place = places.TryGetValue(node.Id, out var at) ? at : default;
            _places[node.Id] = place;
            Canvas.SetLeft(drawn.Box, place.X);
            Canvas.SetTop(drawn.Box, place.Y);
            Outline(node.Id);
        }

        if (
            Armed is { } armed
            && !(_boxes.TryGetValue(armed.Node, out var source) && armed.Port < source.Node.Ports.Length)
        )
        {
            Disarm();
        }

        _links.Nodes = nodes;
        _links.Places = _places;
        _links.Selected = Selected;
        _links.InvalidateVisual();
    }

    /// <summary>Scrolls and zooms so the whole graph is seen, never above full size.</summary>
    public void Fit()
    {
        if (_places.Count == 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var all = Extent();
        Zoom = Math.Clamp(Math.Min((Bounds.Width - 48) / all.Width, (Bounds.Height - 48) / all.Height), MinZoom, 1);
        _offset = new Vector(24 - (all.X * Zoom), 24 - (all.Y * Zoom));
        Apply();
    }

    /// <summary>Shows the start of the graph at a readable size.</summary>
    public void Home()
    {
        if (_places.Count == 0)
        {
            return;
        }

        var all = Extent();
        var fit = Math.Min((Bounds.Width - 48) / all.Width, (Bounds.Height - 48) / all.Height);
        Zoom = Math.Clamp(fit, 0.75, 1);
        _offset = new Vector(24 - (all.X * Zoom), 24 - (all.Y * Zoom));
        Apply();
    }

    /// <summary>Zooms around the middle of the view.</summary>
    public void ZoomBy(double factor) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), factor);

    /// <summary>Scrolls just enough to show a node.</summary>
    public void Reveal(string id)
    {
        if (!_boxes.TryGetValue(id, out var drawn) || Bounds.Width <= 0)
        {
            return;
        }

        var at = _places[id];
        var box = new Rect(
            (at.X * Zoom) + _offset.X,
            (at.Y * Zoom) + _offset.Y,
            GraphNode.Width * Zoom,
            drawn.Node.Height * Zoom
        );
        var x = box.Right > Bounds.Width ? Bounds.Width - box.Right - 16 : 0;
        x = box.Left + x < 0 ? 16 - box.Left : x;
        var y = box.Bottom > Bounds.Height ? Bounds.Height - box.Bottom - 16 : 0;
        y = box.Top + y < 0 ? 16 - box.Top : y;
        _offset += new Vector(x, y);
        Apply();
    }

    /// <summary>Stops waiting for the target of a link.</summary>
    public void Disarm()
    {
        if (Armed is null)
        {
            return;
        }

        Armed = null;
        _links.Loose = null;
        _links.InvalidateVisual();
        ArmedChanged?.Invoke();
    }

    private Rect Extent()
    {
        var left = _places.Values.Min(static at => at.X);
        var top = _places.Values.Min(static at => at.Y);
        var right = _places.Values.Max(static at => at.X) + GraphNode.Width;
        var bottom = _places.Max(pair => pair.Value.Y + _boxes[pair.Key].Node.Height);
        // Links that go back arrive from above, so the top keeps room for them.
        return new Rect(left, top - 50, right - left, bottom - top + 50);
    }

    private void ZoomAt(Point at, double factor)
    {
        var zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        _offset = new Vector(at.X, at.Y) - ((new Vector(at.X, at.Y) - _offset) * (zoom / Zoom));
        Zoom = zoom;
        Apply();
    }

    private void Apply()
    {
        _world.RenderTransform = new MatrixTransform(
            Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(_offset)
        );
        ZoomChanged?.Invoke();
    }

    private Point ToWorld(Point at) => new((at.X - _offset.X) / Zoom, (at.Y - _offset.Y) / Zoom);

    private string? NodeAt(Point world)
    {
        foreach (var (id, at) in _places)
        {
            if (new Rect(at.X, at.Y, GraphNode.Width, _boxes[id].Node.Height).Contains(world))
            {
                return id;
            }
        }

        return null;
    }

    private static Hit? HitOf(object? source)
    {
        for (var visual = source as Visual; visual is not null and not GraphView; visual = visual.GetVisualParent())
        {
            if (visual is Control { Tag: Hit hit })
            {
                return hit;
            }
        }

        return null;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed)
        {
            return;
        }

        _dragged = false;
        _pressedAt = point.Position;
        _pressed = point.Properties.IsMiddleButtonPressed ? null : HitOf(e.Source);
        _panning = _pressed is null;
        if (_pressed is { } hit)
        {
            _from = _places.GetValueOrDefault(hit.Node);
        }
        else
        {
            e.Pointer.Capture(this);
            Focus();
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        var held = e.GetCurrentPoint(this).Properties;
        if (!held.IsLeftButtonPressed && !held.IsMiddleButtonPressed)
        {
            _pressed = null;
            _panning = false;
            if (Armed is not null)
            {
                Loose(ToWorld(at));
            }

            return;
        }

        var moved = at - _pressedAt;
        if (!_dragged && Math.Abs(moved.X) < DragThreshold && Math.Abs(moved.Y) < DragThreshold)
        {
            return;
        }

        if (_panning)
        {
            _dragged = true;
            _offset += new Vector(moved.X, moved.Y);
            _pressedAt = at;
            Apply();
        }
        else if (_pressed is { Port: { } port } hit)
        {
            if (CanLink)
            {
                _dragged = true;
                Arm(new GraphPortRef(hit.Node, port));
                Loose(ToWorld(at));
            }
        }
        else if (_pressed is { } box && _boxes.TryGetValue(box.Node, out var drawn))
        {
            _dragged = true;
            var place = _from + (new Point(moved.X, moved.Y) / Zoom);
            _places[box.Node] = place;
            Canvas.SetLeft(drawn.Box, place.X);
            Canvas.SetTop(drawn.Box, place.Y);
            _links.InvalidateVisual();
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        var at = ToWorld(e.GetPosition(this));
        var pressed = _pressed;
        _pressed = null;
        if (_panning)
        {
            _panning = false;
            if (!_dragged && e.InitialPressMouseButton == MouseButton.Left)
            {
                if (Armed is not null)
                {
                    Disarm();
                }
                else
                {
                    NodeSelected?.Invoke(null);
                }
            }

            return;
        }

        if (!_dragged || pressed is not { } hit)
        {
            return;
        }

        if (hit.Port is not null)
        {
            if (Armed is { } from)
            {
                Disarm();
                LinkRequested?.Invoke(new GraphLinkRequest(from, NodeAt(at), at));
            }
        }
        else if (_places.TryGetValue(hit.Node, out var place))
        {
            NodeMoved?.Invoke(hit.Node, place);
        }
    }

    private void Arm(GraphPortRef port)
    {
        if (Armed == port)
        {
            return;
        }

        Armed = port;
        ArmedChanged?.Invoke();
    }

    private void Loose(Point to)
    {
        _links.Loose =
            Armed is { } port && _places.TryGetValue(port.Node, out var from)
                ? (from + new Point(GraphNode.Width, GraphNode.PortOffset(port.Port)), to)
                : null;
        _links.InvalidateVisual();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            ZoomAt(e.GetPosition(this), e.Delta.Y > 0 ? 1.1 : 1 / 1.1);
        }
        else
        {
            var delta = (e.KeyModifiers & KeyModifiers.Shift) != 0 ? new Vector(e.Delta.Y, e.Delta.X) : e.Delta;
            _offset += delta * 50;
            Apply();
        }

        e.Handled = true;
    }

    private void OnMagnify(object? sender, PointerDeltaEventArgs e)
    {
        ZoomAt(e.GetPosition(this), 1 + e.Delta.X);
        e.Handled = true;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var step = e.Key switch
        {
            Key.Left => new Vector(1, 0),
            Key.Right => new Vector(-1, 0),
            Key.Up => new Vector(0, 1),
            Key.Down => new Vector(0, -1),
            _ => default,
        };

        if (
            step != default
            && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0
            && Selected is { } id
            && _boxes.TryGetValue(id, out var drawn)
        )
        {
            var place = _places[id] - (new Point(step.X, step.Y) * 20);
            _places[id] = place;
            Canvas.SetLeft(drawn.Box, place.X);
            Canvas.SetTop(drawn.Box, place.Y);
            _links.InvalidateVisual();
            NodeMoved?.Invoke(id, place);
        }
        else if (step != default)
        {
            _offset += step * 60;
            Apply();
        }
        else if (e.Key is Key.Add or Key.OemPlus)
        {
            ZoomBy(1.2);
        }
        else if (e.Key is Key.Subtract or Key.OemMinus)
        {
            ZoomBy(1 / 1.2);
        }
        else if (e.Key == Key.Escape && Armed is not null)
        {
            Disarm();
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    // Tab walks the boxes; one out of view is brought in. A click never scrolls.
    private void OnChildFocused(object? sender, FocusChangedEventArgs e)
    {
        if (e.NavigationMethod == NavigationMethod.Tab && HitOf(e.Source) is { } hit)
        {
            Reveal(hit.Node);
        }
    }

    private void Outline(string? id)
    {
        if (
            id is null
            || !_boxes.TryGetValue(id, out var drawn)
            || drawn.Box is not Panel panel
            || panel.Children[0] is not Border border
        )
        {
            return;
        }

        var selected = id == Selected;
        border.BorderThickness = new Thickness(selected ? 2 : 1);
        border.BorderBrush =
            selected
            && this.TryFindResource("HighlightBrush", ActualThemeVariant, out var found)
            && found is IBrush highlight
                ? highlight
                : Edge;
    }

    private Panel Box(GraphNode node)
    {
        var rows = new StackPanel();
        var title = Row(
            node.Title,
            GraphNode.TitleHeight,
            FormattableString.Invariant($"Line {node.Id}"),
            new Hit(node.Id, null)
        );
        title.FontWeight = FontWeight.SemiBold;
        title.Click += (_, _) => Pick(node.Id);
        rows.Children.Add(title);

        var text = new TextBlock
        {
            Text = node.Text,
            Height = GraphNode.TextHeight,
            Padding = new Thickness(10, 4),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 3,
            Background = Brushes.Transparent,
            Tag = new Hit(node.Id, null),
        };
        AutomationProperties.SetName(text, FormattableString.Invariant($"Text of {node.Id}"));
        ToolTip.SetTip(text, node.Text);
        text.PointerReleased += (_, _) =>
        {
            if (!_dragged)
            {
                Pick(node.Id);
            }
        };
        rows.Children.Add(text);

        for (var index = 0; index < node.Ports.Length; index++)
        {
            var port = new GraphPortRef(node.Id, index);
            var row = Row(
                node.Ports[index].Text,
                GraphNode.PortHeight,
                FormattableString.Invariant($"Choice {index + 1} of {node.Id}"),
                new Hit(node.Id, index)
            );
            row.Click += (_, _) =>
            {
                if (_dragged)
                {
                    return;
                }

                if (!CanLink)
                {
                    Pick(node.Id);
                }
                else if (Armed == port)
                {
                    Disarm();
                }
                else
                {
                    NodeSelected?.Invoke(node.Id);
                    Arm(port);
                }
            };
            rows.Children.Add(row);
        }

        if (node.CanAddPort)
        {
            var add = Row(
                "+ Add choice",
                GraphNode.PortHeight,
                FormattableString.Invariant($"Add choice to {node.Id}"),
                new Hit(node.Id, null)
            );
            add.Opacity = 0.75;
            add.Click += (_, _) =>
            {
                if (!_dragged)
                {
                    PortRequested?.Invoke(node.Id);
                }
            };
            rows.Children.Add(add);
        }

        var border = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Child = rows,
            Tag = new Hit(node.Id, null),
        };
        border.Bind(Border.BackgroundProperty, border.GetResourceObservable("PanelBackground2"));
        border.BorderBrush = Edge;

        var box = new Panel
        {
            Width = GraphNode.Width,
            Height = node.Height,
            Children = { border },
        };
        if (node.Marked)
        {
            var dashes = new Rectangle
            {
                Margin = new Thickness(-5),
                StrokeThickness = 2,
                StrokeDashArray = [4, 3],
                RadiusX = 9,
                RadiusY = 9,
                IsHitTestVisible = false,
            };
            dashes.Bind(Shape.StrokeProperty, dashes.GetResourceObservable("HighlightBrush"));
            box.Children.Add(dashes);
        }

        return box;
    }

    // A click on a node: the target of a waiting link, or a selection.
    private void Pick(string id)
    {
        if (_dragged)
        {
            return;
        }

        if (Armed is { } from)
        {
            Disarm();
            LinkRequested?.Invoke(new GraphLinkRequest(from, id, _places.GetValueOrDefault(id)));
            return;
        }

        NodeSelected?.Invoke(id);
    }

    private static Button Row(string text, double height, string name, Hit hit)
    {
        var button = new Button
        {
            Content = text,
            Height = height,
            MinHeight = height,
            Padding = new Thickness(10, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = default,
            ContentTemplate = new FuncDataTemplate<string>(
                (value, _) =>
                    new TextBlock
                    {
                        Text = value,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextWrapping = TextWrapping.NoWrap,
                    }
            ),
            Tag = hit,
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, text);
        return button;
    }

    private readonly record struct Hit(string Node, int? Port);

    private sealed class LinkLayer : Control
    {
        public IReadOnlyList<GraphNode> Nodes { get; set; } = [];

        public Dictionary<string, Point> Places { get; set; } = [];

        public string? Selected { get; set; }

        public (Point From, Point To)? Loose { get; set; }

        public override void Render(DrawingContext context)
        {
            var accent =
                this.TryFindResource("HighlightBrush", ActualThemeVariant, out var other) && other is IBrush a
                    ? a
                    : Brushes.DodgerBlue;
            var quiet = new Pen(Brushes.Gray, 2);
            var loud = new Pen(accent, 3.5);
            foreach (var node in Nodes)
            {
                if (!Places.TryGetValue(node.Id, out var at))
                {
                    continue;
                }

                for (var port = 0; port < node.Ports.Length; port++)
                {
                    var from = at + new Point(GraphNode.Width, GraphNode.PortOffset(port));
                    var picked = node.Id == Selected;
                    context.DrawEllipse(picked ? accent : Brushes.Gray, null, from, 5, 5);
                    if (node.Ports[port].Target is { } target && Places.TryGetValue(target, out var to))
                    {
                        // A link that goes back comes in from above, clear of the links going forward.
                        var back = to.X < from.X;
                        var end =
                            to + (back ? new Point(GraphNode.Width / 2, 0) : new Point(0, GraphNode.TitleHeight / 2));
                        Curve(context, from, end, back, picked ? loud : quiet, picked ? accent : Brushes.Gray);
                    }
                }
            }

            if (Loose is { } loose)
            {
                Curve(context, loose.From, loose.To, false, loud, accent);
            }
        }

        private static void Curve(DrawingContext context, Point from, Point to, bool fromAbove, Pen pen, IBrush head)
        {
            var pull = Math.Clamp(Math.Abs(to.X - from.X) / 2, 60, 220);
            var into = fromAbove ? new Vector(0, 1) : new Vector(1, 0);
            var across = new Vector(-into.Y, into.X);
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                path.BeginFigure(from, false);
                path.CubicBezierTo(
                    from + new Point(fromAbove ? 80 : pull, 0),
                    to - (into * (fromAbove ? 110 : pull)),
                    to
                );
                path.EndFigure(false);
            }

            context.DrawGeometry(null, pen, curve);
            var arrow = new StreamGeometry();
            using (var path = arrow.Open())
            {
                path.BeginFigure(to, true);
                path.LineTo(to - (into * 11) + (across * 6));
                path.LineTo(to - (into * 11) - (across * 6));
                path.EndFigure(true);
            }

            context.DrawGeometry(head, null, arrow);
        }
    }
}
