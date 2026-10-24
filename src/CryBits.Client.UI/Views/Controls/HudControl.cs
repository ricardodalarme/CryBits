using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CryBits.Client.UI.Theme;
using CryBits.UI.Hud;
using CryBits.UI.Theme;

namespace CryBits.Client.UI.Views.Controls;

/// <summary>
/// Renders a typed <see cref="HudFrame"/> as Avalonia controls.
/// </summary>
/// <remarks>
/// <para>
/// The control owns no game state and no timer. It binds a <see cref="HudBinder"/> to a
/// <see cref="HudViewState"/>, resolves a frame for its arranged size, and reconciles one child control per
/// non-container element. On a later frame it updates the existing control instead of rebuilding the
/// visual tree, so a health change does not recreate the chat log.
/// </para>
/// <para>
/// Geometry comes from the UI model in device-independent pixels; colors, font sizes, and spacing come from
/// the <see cref="UiTheme"/> the binder holds. A view tick that changes a value never mutates the document
/// or the view state.
/// </para>
/// <para>
/// Buttons raise <see cref="ActionRequested"/> with a stable element id; the screen decides what the action
/// means. Text and bar controls are not hit-testable, so a click on the HUD background reaches the game
/// viewport.
/// </para>
/// <para>
/// <b>Deferred rendering scope.</b> The control draws text with the Avalonia default font and paints
/// <see cref="HudElementKind.Image"/> elements as themed placeholders. Glyph rasterization from the content
/// font atlas and UI-atlas image decoding belong to W8-H: <see cref="HudElement.Font"/> and
/// <see cref="HudElement.Image"/> already carry the asset identities, so the host can replace the text and
/// image factories without changing the document, the binder, or this contract.
/// </para>
/// </remarks>
public sealed class HudControl : Canvas
{
    /// <summary>The binder property.</summary>
    public static readonly StyledProperty<HudBinder?> BinderProperty =
        AvaloniaProperty.Register<HudControl, HudBinder?>(nameof(Binder));

    /// <summary>The view-state property.</summary>
    public static readonly StyledProperty<HudViewState?> ViewStateProperty =
        AvaloniaProperty.Register<HudControl, HudViewState?>(nameof(ViewState));

    private readonly Dictionary<HudElementId, Control> _controls = [];
    private readonly Dictionary<string, IBrush> _brushes = new(StringComparer.Ordinal);
    private UiTheme? _theme;

    static HudControl()
    {
        AffectsRender<HudControl>(BinderProperty, ViewStateProperty);
    }

    /// <summary>Creates the control.</summary>
    public HudControl()
    {
        ClipToBounds = false;
        SizeChanged += OnSizeChanged;
    }

    /// <summary>Raised when a HUD button is clicked.</summary>
    public event EventHandler<HudActionEventArgs>? ActionRequested;

    /// <summary>The binder the control renders.</summary>
    public HudBinder? Binder
    {
        get => GetValue(BinderProperty);
        set => SetValue(BinderProperty, value);
    }

    /// <summary>The view state the control renders.</summary>
    public HudViewState? ViewState
    {
        get => GetValue(ViewStateProperty);
        set => SetValue(ViewStateProperty, value);
    }

    /// <summary>The last resolved frame.</summary>
    public HudFrame Frame { get; private set; } = HudFrame.Empty;

    /// <summary>Requests one frame from the host.</summary>
    /// <remarks>
    /// A host-driven game loop calls this when its surface has a new frame to present. The control does not
    /// run a timer of its own; the host owns the cadence.
    /// </remarks>
    public void InvalidateFrame() => InvalidateVisual();

    /// <summary>The controls created for the current frame, keyed by element id.</summary>
    public IReadOnlyDictionary<HudElementId, Control> Elements => _controls;

    /// <summary>Looks up the control created for one element.</summary>
    /// <param name="id">The element id.</param>
    /// <param name="control">The control, when the element draws one.</param>
    /// <returns><see langword="true"/> when the element has a control.</returns>
    public bool TryGetElementControl(HudElementId id, out Control? control) => _controls.TryGetValue(id, out control);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        // The frame is resolved on a property or size change, never here: measuring must stay side-effect
        // free. The canvas measures the children it already has; the HUD reports the arranged cell.
        base.MeasureOverride(availableSize);

        return new Size(
            double.IsFinite(availableSize.Width) ? availableSize.Width : 0,
            double.IsFinite(availableSize.Height) ? availableSize.Height : 0);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BinderProperty || change.Property == ViewStateProperty)
        {
            Bind(Bounds.Size);
            InvalidateVisual();
        }
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        Bind(e.NewSize);
        InvalidateVisual();
    }

    /// <summary>Resolves the frame for a toolkit size.</summary>
    /// <param name="size">The arranged size in device-independent pixels.</param>
    public void Bind(Size size)
    {
        double width = double.IsFinite(size.Width) ? size.Width : Bounds.Width;
        double height = double.IsFinite(size.Height) ? size.Height : Bounds.Height;
        Bind(HudViewport.FromSize(width, height));
    }

    /// <summary>Resolves the frame and reconciles the child controls.</summary>
    /// <param name="viewport">The viewport to lay the document out for.</param>
    public void Bind(HudViewport viewport)
    {
        HudBinder? binder = Binder;
        if (binder is null)
        {
            Frame = HudFrame.Empty;
            Clear();
            return;
        }

        if (!ReferenceEquals(_theme, binder.Theme))
        {
            _theme = binder.Theme;
            _brushes.Clear();
        }

        Frame = binder.Bind(viewport, ViewState ?? HudViewState.Empty);
        Reconcile();
    }

    private void Clear()
    {
        foreach (Control control in _controls.Values)
        {
            Children.Remove(control);
        }

        _controls.Clear();
    }

    private void Reconcile()
    {
        var live = new HashSet<HudElementId>(Frame.Elements.Length);
        var tabIndex = 0;

        foreach (HudElementFrame frame in Frame.Elements)
        {
            if (frame.Kind == HudElementKind.Container)
            {
                continue;
            }

            live.Add(frame.Id);
            Control? existing = _controls.TryGetValue(frame.Id, out Control? candidate) ? candidate : null;
            if (existing is not null && !Matches(existing, frame.Kind))
            {
                // A document revision may change an id's kind. The old control cannot be patched into the
                // new shape, so it is replaced; every other frame keeps its control.
                Children.Remove(existing);
                _controls.Remove(frame.Id);
                existing = null;
            }

            Control control = existing ?? Create(frame);
            Update(control, frame, tabIndex);
            if (frame.IsFocusable)
            {
                tabIndex++;
            }

            if (!_controls.ContainsKey(frame.Id))
            {
                _controls[frame.Id] = control;
                Children.Add(control);
            }
        }

        if (_controls.Count != live.Count)
        {
            var stale = new List<HudElementId>();
            foreach (HudElementId id in _controls.Keys)
            {
                if (!live.Contains(id))
                {
                    stale.Add(id);
                }
            }

            foreach (HudElementId id in stale)
            {
                Control removed = _controls[id];
                Children.Remove(removed);
                _controls.Remove(id);
            }
        }
    }

    private static bool Matches(Control control, HudElementKind kind) => kind switch
    {
        HudElementKind.Text => control is TextBlock,
        HudElementKind.Bar => control is Grid,
        HudElementKind.Button => control is Button,
        HudElementKind.Image => control is Border,
        _ => false,
    };

    private Control Create(HudElementFrame frame) => frame.Kind switch
    {
        HudElementKind.Text => new TextBlock
        {
            ClipToBounds = true,
            IsHitTestVisible = false,
            TextWrapping = TextWrapping.Wrap,
        },
        HudElementKind.Bar => CreateBar(),
        HudElementKind.Button => CreateButton(frame),
        HudElementKind.Image => new Border { IsHitTestVisible = false },
        _ => new Border { IsHitTestVisible = false },
    };

    private Control CreateBar()
    {
        var track = new Border();
        var fill = new Border();
        var text = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        var grid = new Grid { ClipToBounds = true };
        grid.Children.Add(track);
        grid.Children.Add(fill);
        grid.Children.Add(text);
        return grid;
    }

    private Control CreateButton(HudElementFrame frame)
    {
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        button.Click += (_, _) => ActionRequested?.Invoke(this, new HudActionEventArgs(frame.Id));
        AutomationProperties.SetAutomationId(button, frame.Id.Value);
        return button;
    }

    private void Update(Control control, HudElementFrame frame, int tabIndex)
    {
        Canvas.SetLeft(control, frame.Bounds.X);
        Canvas.SetTop(control, frame.Bounds.Y);
        control.Width = frame.Bounds.Width;
        control.Height = frame.Bounds.Height;
        control.IsVisible = frame.IsVisible;
        control.ZIndex = frame.ZOrder;
        AutomationProperties.SetAutomationId(control, frame.Id.Value);
        switch (frame.Kind)
        {
            case HudElementKind.Text when control is TextBlock text:
                ApplyText(text, frame);
                AutomationProperties.SetName(text, frame.Text);
                break;

            case HudElementKind.Bar when control is Grid grid:
                ApplyBar(grid, frame);
                break;

            case HudElementKind.Button when control is Button button:
                button.Content = frame.Text;
                button.FontSize = FontSize(frame.TextStyleToken);
                button.Foreground = Brush(TextColorToken(frame.TextStyleToken));
                button.IsTabStop = frame.IsFocusable;
                KeyboardNavigation.SetTabIndex(button, tabIndex);
                AutomationProperties.SetName(button, frame.Text);
                break;

            case HudElementKind.Image when control is Border image:
                image.Background = Brush(UiThemeTokenNames.SurfaceRaised);
                image.BorderBrush = Brush(UiThemeTokenNames.Border);
                image.BorderThickness = new Thickness(1);
                AutomationProperties.SetName(image, frame.Id.Value);
                break;

            default:
                break;
        }
    }

    private void ApplyText(TextBlock text, HudElementFrame frame)
    {
        text.Text = frame.Text;
        text.FontSize = FontSize(frame.TextStyleToken);
        text.Foreground = Brush(TextColorToken(frame.TextStyleToken));
        text.FontWeight = _theme is not null
            && !string.IsNullOrEmpty(frame.TextStyleToken)
            && _theme.TryGetTextStyle(frame.TextStyleToken, out UiTextStyle? style)
            && style.IsBold
                ? FontWeight.SemiBold
                : FontWeight.Normal;
    }

    private void ApplyBar(Grid grid, HudElementFrame frame)
    {
        string accent = AccentToken(frame.Id);
        var track = (Border)grid.Children[0];
        var fill = (Border)grid.Children[1];
        var text = (TextBlock)grid.Children[2];

        track.Background = Brush(UiThemeTokenNames.SurfaceRaised);
        track.BorderBrush = Brush(UiThemeTokenNames.Border);
        track.BorderThickness = new Thickness(1);

        int filled = (int)((long)frame.Bounds.Width * Math.Clamp(frame.FillPermille, 0, 1000) / 1000);
        fill.Background = Brush(accent);
        fill.HorizontalAlignment = HorizontalAlignment.Left;
        fill.Width = Math.Max(0, filled);
        fill.Height = frame.Bounds.Height;

        // The value sits on a small surface chip so it stays readable over the fill and over an empty
        // track: the chip is the theme surface and the style color clears the AA contrast floor on it.
        text.Padding = new Thickness(4, 0);
        text.Background = Brush(UiThemeTokenNames.Surface);
        text.Text = frame.Text;
        text.FontSize = FontSize(frame.TextStyleToken);
        text.Foreground = Brush(TextColorToken(frame.TextStyleToken));
        AutomationProperties.SetName(grid, frame.Text);
    }

    private string AccentToken(HudElementId id)
    {
        if (Binder is null || !Binder.Runtime.TryGetElement(id, out HudElement? element))
        {
            return UiThemeTokenNames.Accent;
        }

        return element.Binding switch
        {
            HudBindingKind.Health => UiThemeTokenNames.Health,
            HudBindingKind.Mana => UiThemeTokenNames.Mana,
            HudBindingKind.Experience => UiThemeTokenNames.Experience,
            _ => UiThemeTokenNames.Accent,
        };
    }

    private string TextColorToken(string styleToken) =>
        _theme is not null
        && !string.IsNullOrEmpty(styleToken)
        && _theme.TryGetTextStyle(styleToken, out UiTextStyle? style)
            ? ColorTokenOf(style.Color)
            : UiThemeTokenNames.TextPrimary;

    /// <summary>Finds the theme color token a style color came from, or the primary text token.</summary>
    private string ColorTokenOf(UiColor color)
    {
        if (_theme is null)
        {
            return UiThemeTokenNames.TextPrimary;
        }

        foreach (UiColorToken token in _theme.Colors)
        {
            if (token.Color == color)
            {
                return token.Token;
            }
        }

        return UiThemeTokenNames.TextPrimary;
    }

    private double FontSize(string styleToken)
    {
        // The application resources carry the theme size multiplied by the player's text scale. Reading
        // them keeps the HUD in step with the shell when the settings overlay changes the scale.
        if (!string.IsNullOrEmpty(styleToken)
            && Application.Current is { } application
            && application.TryGetResource(
                UiThemeResourceKeys.Font(styleToken),
                null,
                out object? value)
            && value is double size)
        {
            return size;
        }

        return _theme is not null
            && !string.IsNullOrEmpty(styleToken)
            && _theme.TryGetTextStyle(styleToken, out UiTextStyle? style)
                ? style.SizePixels
                : 14;
    }

    private IBrush Brush(string token)
    {
        if (_brushes.TryGetValue(token, out IBrush? brush))
        {
            return brush;
        }

        brush = _theme is not null
            ? new SolidColorBrush(UiThemeResources.ToColor(_theme.GetColor(token)))
            : new SolidColorBrush(Colors.Transparent);

        _brushes[token] = brush;
        return brush;
    }
}

/// <summary>
/// The event a HUD button raises.
/// </summary>
public sealed class HudActionEventArgs : EventArgs
{
    /// <summary>Creates the event args.</summary>
    /// <param name="elementId">The stable id of the clicked element.</param>
    public HudActionEventArgs(HudElementId elementId) => ElementId = elementId;

    /// <summary>The stable id of the clicked element.</summary>
    public HudElementId ElementId { get; }
}
