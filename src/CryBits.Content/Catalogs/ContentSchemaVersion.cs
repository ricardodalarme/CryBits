namespace CryBits.Content.Catalogs;

/// <summary>
/// The version of the content model described by a <see cref="ContentSnapshot"/>.
/// </summary>
/// <remarks>
/// <para>
/// The version is compared for equality and ordering only. It identifies the shape of the content
/// model, not the data itself; a change to the data is a new
/// <see cref="CryBits.Core.Ids.ContentRevision"/>, while a change to the shape of the model bumps
/// this value. Adding named sprite sheet definitions to asset descriptors bumped it to version 2;
/// the asset section version was bumped with it, while the bundle container format stayed at
/// version 1 because its envelope did not change. Replacing potion effects with shared item
/// effects bumped it to version 3; the definitions section version was bumped with it. Adding
/// autotile rules to tilesets bumped it to version 4, with the definitions section at version 4.
/// Adding layered looks and item appearance overrides bumped it to version 5, with the definitions
/// section at version 5. Adding data-defined stats, vitals, equipment slots, item categories, damage
/// types and rarities bumped it to version 6, with the definitions section at version 6. Adding fair play
/// rules bumped it to version 8. Adding shared conditions on items and dialogue, and targets, chance,
/// formulas and conditions on effects, bumped it to version 9. Map darkness, styled tile lights,
/// weathers and day-and-night rules bumped it to version 10.
/// Class growth, level rewards, NPC levels and experience scaling bumped it to version 15.
/// Weapon attack profiles on items bumped it to version 17.
/// Map events and their placements bumped it to version 20.
/// Repeat, break, notice and sound event commands bumped it to version 22.
/// Calling shared events and the arrive trigger bumped it to version 24.
/// Locked dialogue choices bumped it to version 25.
/// Talk, reach and variable quest goals bumped it to version 26.
/// Repeatable and daily quests bumped it to version 28.
/// Visual effects and the play_visual effect bumped it to version 29.
/// Animated pictures, glow and depth of visual effects bumped it to version 30.
/// Mirrored animation pictures bumped it to version 32; 30 and 31 are for visual effects.
/// Light, flash and shake of visual effects bumped it to version 33.
/// The priority of a visual effect bumped it to version 35.
/// Turning effects and beams bumped it to version 36.
/// The next animation and the marks of a sprite sheet animation bumped it to version 37.
/// Shop, walk and face event commands and pages that hold the player bumped it to version 39.
/// Hand and head anchors and held look layers bumped it to version 40.
/// The moments that start effects bumped it to version 42.
/// Music, visual-effect and NPC event commands bumped it to version 43.
/// Per-map minimap visibility and picture overrides bumped it to version 44.
/// Look, title, name colour and quest event commands bumped it to version 45.
/// The rule that marks monsters on the minimap bumped it to version 46.
/// Event triggers without a place bumped it to version 47; 46 belongs to the minimap.
/// Chat commands made from events bumped it to version 48.
/// Per-map fog over unvisited places bumped it to version 49.
/// The effect that sets where a character respawns bumped it to version 50.
/// </para>
/// <para>
/// The value carries no validation of its own so a future version can be constructed before this
/// assembly knows about it. <see cref="ContentSnapshot"/> rejects versions that are not positive,
/// which keeps <see langword="default"/> out of a snapshot.
/// </para>
/// </remarks>
/// <param name="Value">The schema version number. Snapshots require a positive value.</param>
public readonly record struct ContentSchemaVersion(int Value)
{
    /// <summary>The schema version produced by the current content model.</summary>
    public static readonly ContentSchemaVersion Current = new(50);
}
