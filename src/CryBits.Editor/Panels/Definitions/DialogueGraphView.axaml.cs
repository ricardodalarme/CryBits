using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nox.Avalonia.Graph;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The dialogue as a graph, with the full form of the selected line beside it.</summary>
public sealed partial class DialogueGraphView : UserControl
{
    private readonly GraphView _graph;
    private DialogueGraph? _model;
    private Guid _shown;
    private bool _queued;

    /// <summary>Creates the view.</summary>
    public DialogueGraphView()
    {
        AvaloniaXamlLoader.Load(this);
        _graph = this.FindControl<GraphView>("Graph")!;
        var zoom = this.FindControl<TextBlock>("ZoomText")!;
        var bar = this.FindControl<Border>("LinkBar")!;
        _graph.ZoomChanged += () => zoom.Text = FormattableString.Invariant($"{Math.Round(_graph.Zoom * 100)}%");
        zoom.Text = "100%";
        _graph.ArmedChanged += () => bar.IsVisible = _graph.Armed is not null;
        _graph.NodeSelected += id =>
        {
            _model?.Select(id);
            _graph.Selected = _model?.SelectedId;
        };
        _graph.LinkRequested += request =>
            Edit(model =>
            {
                if (request.Target is null)
                {
                    model.AddLineFrom(request.From.Node, request.From.Port, request.At);
                }
                else
                {
                    model.Connect(request.From.Node, request.From.Port, request.Target);
                }
            });
        _graph.TextEdited += edit => Edit(model => model.SetText(edit.Node, edit.Port, edit.Text));
        _graph.PortRequested += id => Edit(model => model.AddChoice(id));
        _graph.NodeMoved += (id, at) =>
        {
            _model?.Move(id, at);
            Queue();
        };
        _graph.SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width <= 0)
            {
                Dispatcher.UIThread.Post(_graph.Home);
            }
        };
        DataContextChanged += (_, _) => Watch();
    }

    /// <summary>The form of one line, shown for the selected node.</summary>
    private void Watch()
    {
        _model?.Changed -= OnChanged;

        _model = DataContext as DialogueGraph;
        _shown = default;
        if (_model is not null)
        {
            _model.Changed += OnChanged;
            Queue();
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Queue();

    // One drawing for all the changes of one action.
    private void Queue()
    {
        if (_queued)
        {
            return;
        }

        _queued = true;
        Dispatcher.UIThread.Post(Draw, DispatcherPriority.Loaded);
    }

    private void Draw()
    {
        _queued = false;
        if (_model is not { } model)
        {
            return;
        }

        // Drawing a box again drops what is being typed on it, so the drawing waits for the typing to end.
        if (
            TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox typing
            && _graph.IsVisualAncestorOf(typing)
        )
        {
            typing.LostFocus += (_, _) => Queue();
            return;
        }

        model.Metrics = _graph.Metrics;
        var nodes = model.Build();
        _graph.Show(nodes, model.Places);
        KeepPlainNames(nodes);
        _graph.Selected = model.SelectedId;
        if (_shown != model.Dialogue)
        {
            _shown = model.Dialogue;
            _graph.Disarm();
            _graph.Home();
        }
    }

    // The view adds the badges to a control's name. Tools and tests find a box by its plain name,
    // so the badges are said as help instead.
    private void KeepPlainNames(IReadOnlyList<GraphNode> nodes)
    {
        var plain = new Dictionary<string, (string Name, string Badges)>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            Add($"Line {node.Id}", node.Tags);
            for (var port = 0; port < node.Ports.Length; port++)
            {
                Add(FormattableString.Invariant($"Choice {port + 1} of {node.Id}"), node.Ports[port].Tags);
            }
        }

        foreach (var button in _graph.GetVisualDescendants().OfType<Button>())
        {
            if (plain.TryGetValue(AutomationProperties.GetName(button) ?? string.Empty, out var found))
            {
                AutomationProperties.SetName(button, found.Name);
                AutomationProperties.SetHelpText(button, found.Badges);
            }
        }

        void Add(string name, ImmutableArray<GraphTag> tags)
        {
            if (!tags.IsEmpty)
            {
                var badges = string.Join(", ", tags.Select(tag => tag.Text));
                plain[$"{name}, {badges}"] = (name, badges);
            }
        }
    }

    private void Edit(Action<DialogueGraph> edit)
    {
        if (_model is not { } model)
        {
            return;
        }

        edit(model);
        Queue();
    }

    private void OnAddLine(object? sender, RoutedEventArgs e)
    {
        Edit(model => model.AddLine());

        // After the queued drawing, which makes the box.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_model?.SelectedId is { } added)
                {
                    _graph.Reveal(added);
                }
            },
            DispatcherPriority.Background
        );
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => _graph.ZoomBy(1.2);

    private void OnZoomOut(object? sender, RoutedEventArgs e) => _graph.ZoomBy(1 / 1.2);

    private void OnFit(object? sender, RoutedEventArgs e) => _graph.Fit();

    private void OnTidy(object? sender, RoutedEventArgs e)
    {
        _model?.Tidy();
        // After the queued drawing, which holds the new places.
        Dispatcher.UIThread.Post(_graph.Home, DispatcherPriority.Background);
    }

    private void OnLinkToEnd(object? sender, RoutedEventArgs e)
    {
        if (_graph.Armed is { } from)
        {
            _graph.Disarm();
            Edit(model => model.Connect(from.Node, from.Port, null));
        }
    }

    private void OnLinkToNew(object? sender, RoutedEventArgs e)
    {
        if (_graph.Armed is { } from && _model is { } model)
        {
            _graph.Disarm();
            var at = model.Places.TryGetValue(from.Node, out var place)
                ? place + new Point(GraphMetrics.Default.Width + GraphMetrics.Default.ColumnGap, 0)
                : default;
            Edit(current => current.AddLineFrom(from.Node, from.Port, at));
        }
    }

    private void OnCancelLink(object? sender, RoutedEventArgs e) => _graph.Disarm();
}
