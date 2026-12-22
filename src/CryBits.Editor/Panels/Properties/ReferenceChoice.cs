namespace CryBits.Editor.Panels.Properties;

/// <summary>One selectable reference offered by a property-grid row.</summary>
/// <param name="Id">
/// The stable identity behind the choice, or <see langword="null"/> when the row clears the reference.
/// </param>
/// <param name="Label">The text a game maker reads.</param>
/// <param name="ThumbnailPath">
/// An image file that previews the choice, or <see langword="null"/> when it has no picture.
/// </param>
/// <remarks>
/// The grid knows nothing about assets, maps, NPCs or localization keys. A property supplies the
/// choices and maps <see cref="Id"/> back to its own typed identity when the value is written.
/// </remarks>
public sealed record ReferenceChoice(string? Id, string Label, string? ThumbnailPath = null)
{
    /// <summary>The empty choice that clears the reference.</summary>
    public static ReferenceChoice None { get; } = new(null, "None");

    /// <summary>Whether this choice clears the reference.</summary>
    public bool IsNone => string.IsNullOrEmpty(Id);

    /// <inheritdoc />
    public override string ToString() => Label;
}
