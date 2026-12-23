namespace CryBits.Content.Bundles;

/// <summary>
/// Identifies the logical content section that a bundle payload belongs to.
/// </summary>
/// <remarks>
/// <para>
/// The numeric values are part of the on-disk bundle format and must never be renumbered. Consumers
/// read only the sections they understand and preserve the rest, so a bundle written by a newer
/// compiler still round-trips through an older reader.
/// </para>
/// <para>
/// Unknown values are valid: the enum accepts any <see cref="ushort"/>, and an unrecognised id still
/// participates in the section table and the Merkle root.
/// </para>
/// </remarks>
public enum ContentSectionId : ushort
{
    /// <summary>Compiled asset payloads and the asset manifest.</summary>
    Assets = 1,

    /// <summary>Classes, items, npcs, shops, and tileset definitions.</summary>
    Definitions = 2,

    /// <summary>Map metadata and compressed chunk payloads.</summary>
    Maps = 3,

    /// <summary>Game rule tunables.</summary>
    Rules = 4,

    /// <summary>Localization catalogs keyed by locale.</summary>
    Localization = 5,

    /// <summary>Authored UI documents.</summary>
    UiDocuments = 6,

    /// <summary>Bundle metadata such as the authoring tool version and validation summary.</summary>
    Metadata = 7,

    /// <summary>The client-only Gum interface project files, images and fonts.</summary>
    UiFiles = 8,

    /// <summary>The definitions modules add, one JSON document each.</summary>
    ModuleDefinitions = 9,
}
