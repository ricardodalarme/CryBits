namespace CryBits.Persistence.Models;

/// <summary>
/// One named, versioned module section of a durable character document.
/// </summary>
/// <remarks>
/// A section is stored by name, never by component number, so removing a module keeps its data and adding
/// the module back restores it (ADR-071, ADR-072). <see cref="Version"/> belongs to the module that owns
/// the section; a module upgrades its own older data when it loads it.
/// </remarks>
/// <param name="Name">The component name the section belongs to, such as <c>mygame.mining</c>.</param>
/// <param name="Version">The section format version; at least one.</param>
/// <param name="Data">The serialized section payload.</param>
public sealed record ModuleSaveSection(string Name, int Version, string Data)
{
    /// <summary>The first section format version.</summary>
    public const int FirstVersion = 1;

    /// <summary>The reserved section that lists the stacks a character dropped and nobody picked up.</summary>
    public const string PendingReturnsName = "crybits.pending-returns";

    /// <summary>The section name, never blank.</summary>
    /// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
    public string Name { get; init; } = string.IsNullOrWhiteSpace(Name)
        ? throw new ArgumentException("A module save section must have a name.", nameof(Name))
        : Name;

    /// <summary>The section format version, at least <see cref="FirstVersion"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below <see cref="FirstVersion"/>.</exception>
    public int Version { get; init; } = Version < FirstVersion
        ? throw new ArgumentOutOfRangeException(
            nameof(Version),
            Version,
            $"A module save section version must be at least {FirstVersion}.")
        : Version;

    /// <summary>The serialized section payload, never <see langword="null"/>.</summary>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public string Data { get; init; } = Data ?? throw new ArgumentNullException(nameof(Data));
}
