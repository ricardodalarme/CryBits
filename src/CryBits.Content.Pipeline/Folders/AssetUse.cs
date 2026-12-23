namespace CryBits.Content.Pipeline.Folders;

/// <summary>What an imported file is for, which decides where it goes and how the game reads it.</summary>
public enum AssetUse
{
    /// <summary>A sheet of map tiles.</summary>
    Tiles,

    /// <summary>A character sheet of 3 columns by 4 rows: up, right, down and left.</summary>
    Character,

    /// <summary>A picture of an item.</summary>
    Icon,

    /// <summary>A short sound effect.</summary>
    Sound,

    /// <summary>A music track.</summary>
    Music,
}
