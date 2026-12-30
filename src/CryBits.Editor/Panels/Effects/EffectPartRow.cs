namespace CryBits.Editor.Panels.Effects;

/// <summary>One line of the part list.</summary>
public sealed class EffectPartRow
{
    /// <inheritdoc cref="EffectPartRow" />
    public required EffectPartId Id { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required string Summary { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required bool IsSelected { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required bool CanMoveUp { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required bool CanMoveDown { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required RelayCommand SelectCommand { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required RelayCommand MoveUpCommand { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required RelayCommand MoveDownCommand { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public required RelayCommand RemoveCommand { get; init; }

    /// <inheritdoc cref="EffectPartRow" />
    public string Title => Id.Title;

    /// <inheritdoc cref="EffectPartRow" />
    public bool IsRow => Id.IsRow;

    /// <inheritdoc cref="EffectPartRow" />
    public string SelectName => $"Select part {Title}";

    /// <inheritdoc cref="EffectPartRow" />
    public string UpName => $"Move part {Title} up";

    /// <inheritdoc cref="EffectPartRow" />
    public string DownName => $"Move part {Title} down";

    /// <inheritdoc cref="EffectPartRow" />
    public string RemoveName => $"Remove part {Title}";
}
