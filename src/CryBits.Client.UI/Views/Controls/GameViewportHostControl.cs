using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace CryBits.Client.UI.Views.Controls;

/// <summary>
/// Hosts an <see cref="IGameViewportHost"/> in the Avalonia visual tree.
/// </summary>
/// <remarks>
/// The control translates Avalonia's layout and render callbacks into the narrow host contract: create on
/// first arrange, resize on a changed size or DPI, render on every draw, destroy on detach. It draws nothing
/// itself, so the host owns every pixel of the game area.
/// </remarks>
public sealed class GameViewportHostControl : Control
{
    /// <summary>The host property.</summary>
    public static readonly StyledProperty<IGameViewportHost?> HostProperty =
        AvaloniaProperty.Register<GameViewportHostControl, IGameViewportHost?>(nameof(Host));

    private GameViewportBounds _bounds;
    private bool _created;

    /// <summary>The host that owns the surface.</summary>
    public IGameViewportHost? Host
    {
        get => GetValue(HostProperty);
        set => SetValue(HostProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (_created)
        {
            Host?.Render(_bounds);
        }
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        GameViewportBounds bounds = new(
            finalSize.Width,
            finalSize.Height,
            TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0);

        if (bounds != _bounds)
        {
            _bounds = bounds;
            if (!_created)
            {
                Host?.Create(_bounds);
                _created = true;
            }
            else
            {
                Host?.Resize(_bounds);
            }

            InvalidateVisual();
        }

        return base.ArrangeOverride(finalSize);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _created = false;
        _bounds = default;
        InvalidateArrange();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_created)
        {
            Host?.Destroy();
            _created = false;
        }

        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == HostProperty && _created)
        {
            Host?.Destroy();
            _created = false;
            _bounds = default;
            InvalidateArrange();
        }
    }
}
