namespace CryBits.Content.Maps.Areas;

/// <summary>Whether players can hurt each other on a map.</summary>
public enum MapFightRule : byte
{
    /// <summary>The game's rule applies.</summary>
    Game = 0,

    /// <summary>Players cannot hurt each other.</summary>
    Safe = 1,

    /// <summary>Everyone can attack, whatever the game's rule says.</summary>
    Free = 2,
}
