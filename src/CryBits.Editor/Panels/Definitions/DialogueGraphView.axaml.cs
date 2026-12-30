using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Nox.Avalonia.Graph;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The dialogue as a graph, with the full form of the selected line beside it.</summary>
public sealed partial class DialogueGraphView : UserControl
{
    /// <summary>The form of one line, the same the list uses.</summary>
    public static readonly StyledProperty<IDataTemplate?> InspectorTemplateProperty = AvaloniaProperty.Register<
        DialogueGraphView,
        IDataTemplate?
    >(nameof(InspectorTemplate));

    private readonly GraphView _graph;
    private readonly Decorator _inspector;
    private DialogueGraph? _model;
    private DialogueNodeRow? _inspected;
    private Guid _shown;
    private bool _queued;

    /// <summary>Creates the view.</summary>
    public DialogueGraphView()
    {
        AvaloniaXamlLoader.Load(this);
        _graph = this.FindControl<GraphView>("Graph")!;
        _inspector = this.FindControl<Decorator>("Inspector")!;
        var zoom = this.FindControl<TextBlock>("ZoomText")!;
        var bar = this.FindControl<Border>("LinkBar")!;
        _graph.ZoomChanged += () => zoom.Text = FormattableString.Invariant($"{Math.Round(_graph.Zoom * 100)}%");
        zoom.Text = "100%";
        _graph.ArmedChanged += () => bar.IsVisible = _graph.Armed is not null;
        _graph.NodeSelected += id =>
        {
            _model?.Select(id);
            _graph.Selected = _model?.SelectedId;
            Inspect();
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
    public IDataTemplate? InspectorTemplate
    {
        get => GetValue(InspectorTemplateProperty);
        set => SetValue(InspectorTemplateProperty, value);
    }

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
        if (_model is not { IsShown: true } model)
        {
            // A form left behind the list would answer the list's changes with its own old values.
            _inspected = null;
            _inspector.Child = null;
            return;
        }

        var nodes = model.Build();
        _graph.Show(nodes, model.Places);
        _graph.Selected = model.SelectedId;
        Inspect();
        if (_shown != model.Dialogue)
        {
            _shown = model.Dialogue;
            _graph.Disarm();
            _graph.Home();
        }
    }

    // A new form for each line: a reused one would write the old line's choices into the new one.
    private void Inspect()
    {
        var row = _model?.Selected;
        if (ReferenceEquals(row, _inspected))
        {
            return;
        }

        _inspected = row;
        _inspector.Child = row is null
            ? null
            : new ContentControl { Content = row, ContentTemplate = InspectorTemplate };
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

    private void OnCloseInspector(object? sender, RoutedEventArgs e)
    {
        _model?.Select(null);
        _graph.Selected = null;
        Inspect();
    }
}
