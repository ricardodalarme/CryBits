namespace CryBits.Editors.ViewModels;

/// <summary>
/// The Publish module: diff, publish, promote, roll back, and revision history.
/// </summary>
/// <remarks>
/// The module delegates every operation to the shell so the publish path has one implementation and the
/// audit identity and validation report identity are displayed consistently.
/// </remarks>
public sealed class PublishModuleViewModel : EditorModuleViewModel
{
    /// <summary>Creates the module.</summary>
    /// <param name="shell">The owning shell.</param>
    /// <exception cref="ArgumentNullException"><paramref name="shell"/> is <see langword="null"/>.</exception>
    public PublishModuleViewModel(ShellViewModel shell)
        : base(
            "publish",
            "Publish",
            "Review the diff, store a validated revision, then promote or roll back through the content service.")
    {
        ArgumentNullException.ThrowIfNull(shell);
        Shell = shell;
    }

    /// <summary>The owning shell.</summary>
    public ShellViewModel Shell { get; }
}
