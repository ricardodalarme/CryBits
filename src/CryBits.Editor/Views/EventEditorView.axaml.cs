using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Graph;
using System.ComponentModel;
using System.Globalization;

namespace CryBits.Editor.Views;

/// <summary>The form of one map event.</summary>
public sealed partial class EventEditorView : UserControl
{
    private readonly GraphView _graph;
    private EventEditorForm? _form;
    private string _shape = string.Empty;
    private Dictionary<string, Avalonia.Point> _places = [];
    private bool _queued;

    /// <summary>Creates the view.</summary>
    public EventEditorView()
    {
        InitializeComponent();
        _graph = this.FindControl<GraphView>("CommandGraph")!;
        _graph.NodeSelected += id =>
        {
            if (_form is not null && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var line))
            {
                _form.LineIndex = line;
            }
        };
        _graph.NodeMoved += (id, at) => _places[id] = at;
        _graph.SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width <= 0)
            {
                Dispatcher.UIThread.Post(_graph.Home);
            }
        };
        DataContextChanged += (_, _) => Watch();
    }

    private void Watch()
    {
        if (_form is not null)
        {
            _form.PropertyChanged -= OnFormChanged;
        }

        _form = DataContext as EventEditorForm;
        if (_form is not null)
        {
            _form.PropertyChanged += OnFormChanged;
            Queue();
        }
    }

    private void OnFormChanged(object? sender, PropertyChangedEventArgs e) => Queue();

    // A change of the form raises many properties; one drawing answers them all.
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
        if (_form is not { IsGraphShown: true } form)
        {
            return;
        }

        var nodes = form.Graph();
        // Boxes moved by hand stay until a command is added, removed or leads somewhere else.
        var shape = string.Join(
            '|', nodes.Select(static node => node.Id + ">" + string.Join(',', node.Ports.Select(static port => port.Target))));
        var changed = shape != _shape;
        if (changed)
        {
            _shape = shape;
            _places = GraphLayout.Arrange(nodes, [EventEditorForm.GraphStart]);
        }

        _graph.Show(nodes, _places);
        _graph.Selected = form.LineIndex < 0 ? null : form.LineIndex.ToString(CultureInfo.InvariantCulture);
        if (changed)
        {
            _graph.Home();
        }
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => _graph.ZoomBy(1.2);

    private void OnZoomOut(object? sender, RoutedEventArgs e) => _graph.ZoomBy(1 / 1.2);

    private void OnFit(object? sender, RoutedEventArgs e) => _graph.Fit();
}
