using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Validation;

/// <summary>
/// The Validation module: a focused view over the shell's diagnostics and validation summary.
/// </summary>
/// <remarks>
/// The module does not validate on its own. It delegates to the shell so every editor module shares one
/// validation pass, one cancellation token, and one diagnostics collection.
/// </remarks>
public sealed class ValidationModuleViewModel : EditorModuleViewModel
{
    /// <summary>Creates the module.</summary>
    /// <param name="shell">The owning shell.</param>
    /// <exception cref="ArgumentNullException"><paramref name="shell"/> is <see langword="null"/>.</exception>
    public ValidationModuleViewModel(ShellViewModel shell)
        : base(
            "validation",
            "Validation",
            "Review blocking errors and warnings, then jump to the document that produced them."
        )
    {
        ArgumentNullException.ThrowIfNull(shell);
        Shell = shell;
    }

    /// <summary>The owning shell.</summary>
    public ShellViewModel Shell { get; }
}
