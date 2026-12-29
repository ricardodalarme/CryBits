namespace CryBits.Content.Maps.Areas;

/// <summary>Who gets a copy of a map to themselves.</summary>
public enum MapCopies : byte
{
    /// <summary>Everyone meets on one shared map.</summary>
    Shared,

    /// <summary>Each party gets its own copy; a player without a party gets one alone.</summary>
    Party,

    /// <summary>Each player gets their own copy.</summary>
    Player,
}

/// <summary>Whether a map is copied per party or player, and when an empty copy starts over.</summary>
/// <param name="Kind">Who gets a copy.</param>
/// <param name="ResetSeconds">
/// How long an empty copy waits before it closes, so a lost connection can return to it.
/// <see langword="null"/> means <see cref="DefaultResetSeconds"/>. A shared map ignores it.
/// </param>
public readonly record struct MapCopyRule(MapCopies Kind, int? ResetSeconds = null)
{
    /// <summary>The wait of an empty copy when the map names none.</summary>
    public const int DefaultResetSeconds = 60;

    /// <summary>The longest wait a map may name: one day.</summary>
    public const int MaxResetSeconds = 86_400;

    /// <summary>Whether everyone meets on the same map.</summary>
    public bool IsShared => Kind == MapCopies.Shared;

    /// <summary>The wait that applies, in seconds.</summary>
    public int EffectiveResetSeconds => ResetSeconds ?? DefaultResetSeconds;
}
