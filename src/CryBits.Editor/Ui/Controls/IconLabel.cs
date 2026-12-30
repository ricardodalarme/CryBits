using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace CryBits.Editor.Ui.Controls;

/// <summary>An icon followed by a word, as the content of a toolbar button.</summary>
public sealed class IconLabel : TemplatedControl
{
    /// <summary>The icon geometry.</summary>
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<IconLabel, Geometry?>(
        nameof(Icon)
    );

    /// <summary>The word.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<IconLabel, string?>(
        nameof(Text)
    );

    /// <inheritdoc cref="IconProperty" />
    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <inheritdoc cref="TextProperty" />
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The word, which is how an agent reads the button.</summary>
    public override string ToString() => Text ?? string.Empty;
}
