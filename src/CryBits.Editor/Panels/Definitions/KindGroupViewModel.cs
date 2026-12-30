namespace CryBits.Editor.Panels.Definitions;

/// <summary>A group of the kind tree, which can be folded away.</summary>
public sealed class KindGroupViewModel : ViewModelBase
{
    internal KindGroupViewModel(string title, IReadOnlyList<KindRow> kinds)
    {
        Title = title;
        Kinds = kinds;
        ToggleCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
    }

    /// <summary>The group's name.</summary>
    public string Title { get; }

    /// <summary>Its kinds.</summary>
    public IReadOnlyList<KindRow> Kinds { get; }

    /// <summary>Whether its kinds are shown.</summary>
    public bool IsExpanded
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    /// <summary>Folds or unfolds the group.</summary>
    public RelayCommand ToggleCommand { get; }

    /// <summary>The selected kind when it is one of these.</summary>
    public KindRow? Selected
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value is not null)
            {
                Chosen?.Invoke(value);
            }
        }
    }

    internal event Action<KindRow>? Chosen;
}
