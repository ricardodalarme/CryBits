namespace CryBits.Client.UI.Theme;

/// <summary>
/// The shell's appearance settings that are applied to Avalonia resources.
/// </summary>
/// <remarks>
/// The service is the only mutable appearance state in the shell. A settings screen sets the text scale;
/// the implementation rewrites the theme's font-size resources, so every screen that binds a size through
/// a dynamic resource updates at once.
/// </remarks>
public interface IShellAppearance
{
    /// <summary>The current text scale; <c>1.0</c> is the theme's authored size.</summary>
    double TextScale { get; }

    /// <summary>Applies a text scale to the live application resources.</summary>
    /// <param name="scale">The scale in <c>0.75..2.0</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scale"/> is outside the allowed range.</exception>
    void SetTextScale(double scale);
}
