using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// One assembly image a script may compile against, held as bytes rather than a file path.
/// </summary>
/// <remarks>
/// Reference assemblies shipped with the engine are embedded resources, and a game's script API
/// assembly is loaded from the running program. Both arrive as bytes, so compiling a script never
/// needs the .NET SDK, a game folder path, or a mutable file on disk.
/// </remarks>
public sealed record ScriptReferenceAssembly
{
    /// <summary>Creates a reference assembly from its name and image bytes.</summary>
    /// <param name="name">The display name of the reference, usually the file name.</param>
    /// <param name="image">The metadata-only or implementation assembly image.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is blank or <paramref name="image"/> is empty.</exception>
    public ScriptReferenceAssembly(string name, ImmutableArray<byte> image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (image.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A script reference assembly image must not be empty.", nameof(image));
        }

        Name = name;
        Image = image;
    }

    /// <summary>The display name used to order and identify the reference.</summary>
    public string Name { get; }

    /// <summary>The immutable assembly image.</summary>
    public ImmutableArray<byte> Image { get; }

    /// <summary>Loads a reference assembly image from a file.</summary>
    /// <param name="path">The path of the assembly file.</param>
    /// <returns>The reference assembly named after the file.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is blank.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be read.</exception>
    public static ScriptReferenceAssembly FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var image = ImmutableArray.Create(File.ReadAllBytes(path));
        return new ScriptReferenceAssembly(Path.GetFileName(path), image);
    }
}
