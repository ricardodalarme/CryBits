using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Shell;
using Nox.Avalonia.ColorPicker;

namespace CryBits.Editor.Ui.Controls;

/// <summary>
/// Nox's colour field as the editor uses it: the hex box carries <see cref="Label"/> as its automation
/// name, a shortcut such as save takes what is typed, and <see cref="Value"/> changes once per choice
/// rather than on every step of a drag in the picker.
/// </summary>
public sealed class EditorColorField : ColorField
{
    /// <summary>The automation name.</summary>
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<EditorColorField, string?>(
        nameof(Label)
    );

    /// <summary>The finished colour as hex, or empty.</summary>
    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<EditorColorField, string?>(
        nameof(Value),
        defaultBindingMode: BindingMode.TwoWay
    );

    private TextBox? _text;
    private bool _picking;

    /// <summary>The automation name.</summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The finished colour as hex, or empty.</summary>
    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ColorField);

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _text = e.NameScope.Find<TextBox>("PART_Text");
        _text?.AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        _text?.AddHandler(KeyDownEvent, OnEnter, RoutingStrategies.Tunnel);
        _text?.AddHandler(LostFocusEvent, OnLeft, RoutingStrategies.Tunnel);
        SetName(_text, Label);
        if (e.NameScope.Find<Button>("PART_Swatch") is { Flyout: { } flyout } swatch)
        {
            SetName(swatch, $"Pick {Label}");
            flyout.Opened += (_, _) => _picking = true;
            flyout.Closed += (_, _) =>
            {
                _picking = false;
                SetCurrentValue(ValueProperty, Text);
            };
        }
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty && !string.Equals(Value, Text, StringComparison.Ordinal))
        {
            SetCurrentValue(TextProperty, Value);
        }
        else if (change.Property == TextProperty && !_picking && !string.Equals(Value, Text, StringComparison.Ordinal))
        {
            SetCurrentValue(ValueProperty, Text);
        }
    }

    private static void SetName(Control? control, string? name)
    {
        if (control is not null && name is not null)
        {
            AutomationProperties.SetName(control, name);
        }
    }

    private void OnEnter(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ReportRefusal();
        }
    }

    private void OnLeft(object? sender, RoutedEventArgs e) => ReportRefusal();

    // Nox puts the last colour back when the typed one is not a colour, without a word.
    private void ReportRefusal()
    {
        var typed = _text?.Text;
        Dispatcher.UIThread.Post(() =>
        {
            if (
                !string.Equals(typed, Text, StringComparison.OrdinalIgnoreCase)
                && (!TryRead(typed, out var wanted) || !TryRead(Text, out var kept) || wanted != kept)
                && TopLevel.GetTopLevel(this)?.DataContext is ShellViewModel shell
            )
            {
                shell.StatusMessage = $"{Label}: Not saved. Use a colour like #FFC85A.";
            }
        });
    }

    private static bool TryRead(string? text, out LookTint? tint)
    {
        try
        {
            tint = LookFormFields.ParseTint(text);
            return true;
        }
        catch (ArgumentException)
        {
            tint = null;
            return false;
        }
    }

    // The window saves before the box is left, so the typed colour is taken on the way down.
    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            _text!.RaiseEvent(new FocusChangedEventArgs(LostFocusEvent) { OldFocusedElement = _text });
        }
    }
}
