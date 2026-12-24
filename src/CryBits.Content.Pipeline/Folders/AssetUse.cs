namespace CryBits.Content.Pipeline.Folders;

/// <summary>What an imported file is for, which decides where it goes and how the game reads it.</summary>
public enum AssetUse
{
    /// <summary>A sheet of map tiles.</summary>
    Tiles,

    /// <summary>A character sheet, cut by the layout its size suggests.</summary>
    Character,

    /// <summary>A picture of an item.</summary>
    Icon,

    /// <summary>A short sound effect.</summary>
    Sound,

    /// <summary>A music track.</summary>
    Music,
}
