using CryBits.Content.Assets;

namespace CryBits.Editor.Panels.Animations;

/// <summary>One place on the chosen picture, with its position to read or type.</summary>
public sealed class AnchorRow : ViewModelBase
{
    private readonly AnimationAnchorEditor _editor;
    private readonly AnchorPoint _point;

    internal AnchorRow(AnimationAnchorEditor editor, AnchorPoint point)
    {
        _editor = editor;
        _point = point;
        RemoveCommand = new RelayCommand(() => _editor.Remove(_point), () => _editor.HasOwn(_point));
    }

    /// <summary>Hand or head.</summary>
    public string Name => _point.ToString();

    /// <summary>Takes the point off the picture.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Pixels from the left of the picture.</summary>
    public int? X
    {
        get => _editor.On(_point)?.X;
        set => Move(value, Y);
    }

    /// <summary>Pixels from the top of the picture.</summary>
    public int? Y
    {
        get => _editor.On(_point)?.Y;
        set => Move(X, value);
    }

    /// <inheritdoc />
    public override string ToString() => Name;

    internal void Raise()
    {
        OnPropertyChanged(nameof(X));
        OnPropertyChanged(nameof(Y));
        RemoveCommand.RaiseCanExecuteChanged();
    }

    private void Move(int? x, int? y)
    {
        if (x is { } across && y is { } down && (across, down) != _editor.On(_point))
        {
            _editor.Place(_point, across, down);
        }
    }
}
