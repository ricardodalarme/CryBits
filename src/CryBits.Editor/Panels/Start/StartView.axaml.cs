using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace CryBits.Editor.Panels.Start;

/// <summary>The start screen. Arrows move through the projects and Enter opens the selected one.</summary>
public sealed partial class StartView : UserControl
{
    /// <summary>Creates the view.</summary>
    public StartView()
    {
        AvaloniaXamlLoader.Load(this);
        // Before the search box and the list, which would otherwise each keep these keys for themselves.
        AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
    }

    /// <inheritdoc />
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Dispatcher.UIThread.Post(() => Find<TextBox>("SearchBox")?.Focus(), DispatcherPriority.Background);
    }

    private T? Find<T>(string name)
        where T : Control => this.GetVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name);

    private void OnKeys(object? sender, KeyEventArgs e)
    {
        // A button or the checkbox does its own thing with Enter.
        if (DataContext is not StartViewModel start || e.Source is Button)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down or Key.Up:
                start.Move(e.Key == Key.Down ? 1 : -1);
                if (start.Selected is { } row)
                {
                    Find<ListBox>("ProjectList")?.ScrollIntoView(row);
                }

                break;
            case Key.Enter:
                start.OpenCommand.Execute(null);
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
