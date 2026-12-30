using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Metadata;

namespace CryBits.Editor.Ui.Layout;

/// <summary>
/// The frame of a module: a list panel at the left, the workspace and an inspector at the right, with
/// splitters between them. A side without content takes no room.
/// </summary>
public sealed class ModuleLayout : TemplatedControl
{
    /// <summary>The list and navigation panel.</summary>
    public static readonly StyledProperty<Control?> LeftProperty = AvaloniaProperty.Register<ModuleLayout, Control?>(
        nameof(Left)
    );

    /// <summary>The workspace.</summary>
    public static readonly StyledProperty<Control?> CenterProperty = AvaloniaProperty.Register<ModuleLayout, Control?>(
        nameof(Center)
    );

    /// <summary>The inspector panel.</summary>
    public static readonly StyledProperty<Control?> RightProperty = AvaloniaProperty.Register<ModuleLayout, Control?>(
        nameof(Right)
    );

    /// <summary>The starting width of the left panel.</summary>
    public static readonly StyledProperty<double> LeftWidthProperty = AvaloniaProperty.Register<ModuleLayout, double>(
        nameof(LeftWidth),
        240
    );

    /// <summary>The starting width of the right panel.</summary>
    public static readonly StyledProperty<double> RightWidthProperty = AvaloniaProperty.Register<ModuleLayout, double>(
        nameof(RightWidth),
        265
    );

    /// <summary>Whether the inspector is on screen; a hidden one takes no room.</summary>
    public static readonly StyledProperty<bool> ShowsRightProperty = AvaloniaProperty.Register<ModuleLayout, bool>(
        nameof(ShowsRight),
        true
    );

    private Grid? _grid;
    private Border? _rightPanel;
    private GridSplitter? _leftSplitter;
    private GridSplitter? _rightSplitter;

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _grid = e.NameScope.Find<Grid>("PART_Grid");
        _leftSplitter = e.NameScope.Find<GridSplitter>("PART_LeftSplitter");
        _rightSplitter = e.NameScope.Find<GridSplitter>("PART_RightSplitter");
        _rightPanel = e.NameScope.Find<Border>("PART_Right");
        SizeLeft();
        SizeRight();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Each side on its own, so a change at one side keeps the width dragged at the other.
        if (change.Property == LeftProperty || change.Property == LeftWidthProperty)
        {
            SizeLeft();
        }
        else if (
            change.Property == RightProperty
            || change.Property == RightWidthProperty
            || change.Property == ShowsRightProperty
        )
        {
            SizeRight();
        }
    }

    private void SizeLeft() => Size(0, Left, LeftWidth, _leftSplitter);

    private void SizeRight()
    {
        _rightPanel?.IsVisible = ShowsRight;
        Size(4, ShowsRight ? Right : null, RightWidth, _rightSplitter);
    }

    private void Size(int column, Control? content, double width, GridSplitter? splitter)
    {
        _grid?.ColumnDefinitions[column].Width = content is null ? new GridLength(0) : new GridLength(width);
        splitter?.IsVisible = content is not null;
    }

    /// <inheritdoc cref="LeftProperty" />
    public Control? Left
    {
        get => GetValue(LeftProperty);
        set => SetValue(LeftProperty, value);
    }

    /// <inheritdoc cref="CenterProperty" />
    [Content]
    public Control? Center
    {
        get => GetValue(CenterProperty);
        set => SetValue(CenterProperty, value);
    }

    /// <inheritdoc cref="RightProperty" />
    public Control? Right
    {
        get => GetValue(RightProperty);
        set => SetValue(RightProperty, value);
    }

    /// <inheritdoc cref="ShowsRightProperty" />
    public bool ShowsRight
    {
        get => GetValue(ShowsRightProperty);
        set => SetValue(ShowsRightProperty, value);
    }

    /// <inheritdoc cref="LeftWidthProperty" />
    public double LeftWidth
    {
        get => GetValue(LeftWidthProperty);
        set => SetValue(LeftWidthProperty, value);
    }

    /// <inheritdoc cref="RightWidthProperty" />
    public double RightWidth
    {
        get => GetValue(RightWidthProperty);
        set => SetValue(RightWidthProperty, value);
    }
}
