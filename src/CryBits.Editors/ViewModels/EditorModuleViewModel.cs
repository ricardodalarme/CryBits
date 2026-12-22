namespace CryBits.Editors.ViewModels;

/// <summary>
/// One navigation entry in the editor shell.
/// </summary>
public abstract class EditorModuleViewModel : ViewModelBase
{
    private string _status = string.Empty;

    /// <summary>Creates a module entry.</summary>
    /// <param name="id">The stable navigation identity.</param>
    /// <param name="title">The display title.</param>
    /// <param name="description">The module description.</param>
    /// <exception cref="ArgumentException">The identity or title is blank.</exception>
    protected EditorModuleViewModel(string id, string title, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Id = id;
        Title = title;
        Description = description;
    }

    /// <summary>The stable navigation identity, such as <c>maps</c>.</summary>
    public string Id { get; }

    /// <summary>The display title.</summary>
    public string Title { get; }

    /// <summary>The module description.</summary>
    public string Description { get; }

    /// <summary>The module-local status line.</summary>
    public string Status
    {
        get => _status;
        protected set => SetProperty(ref _status, value);
    }
}
