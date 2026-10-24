namespace CryBits.Editors.ViewModels;

/// <summary>
/// One navigation entry in the editor shell.
/// </summary>
/// <remarks>
/// A deferred module is a labelled placeholder, not fake functionality. The message names the package
/// that will implement it so an author never mistakes the placeholder for a working editor.
/// </remarks>
public class EditorModuleViewModel : ViewModelBase
{
    private string _status = string.Empty;

    /// <summary>Creates a module entry.</summary>
    /// <param name="id">The stable navigation identity.</param>
    /// <param name="title">The display title.</param>
    /// <param name="description">The module description.</param>
    /// <param name="isDeferred">Whether the module is implemented in a later package.</param>
    /// <param name="deferredMessage">The placeholder message when the module is deferred.</param>
    /// <exception cref="ArgumentException">The identity or title is blank.</exception>
    public EditorModuleViewModel(
        string id,
        string title,
        string description,
        bool isDeferred = false,
        string? deferredMessage = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Id = id;
        Title = title;
        Description = description;
        IsDeferred = isDeferred;
        DeferredMessage = deferredMessage;
    }

    /// <summary>The stable navigation identity, such as <c>maps</c>.</summary>
    public string Id { get; }

    /// <summary>The display title.</summary>
    public string Title { get; }

    /// <summary>The module description.</summary>
    public string Description { get; }

    /// <summary>Whether the module is implemented in a later package.</summary>
    public bool IsDeferred { get; }

    /// <summary>The placeholder message, or <see langword="null"/> for an implemented module.</summary>
    public string? DeferredMessage { get; }

    /// <summary>The placeholder label shown by the module view.</summary>
    public string PlaceholderLabel =>
        IsDeferred
            ? FormattableString.Invariant($"Available in a later package. {DeferredMessage}")
            : string.Empty;

    /// <summary>The module-local status line.</summary>
    public string Status
    {
        get => _status;
        protected set => SetProperty(ref _status, value);
    }
}
