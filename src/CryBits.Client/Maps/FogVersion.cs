namespace CryBits.Client.Maps;

/// <summary>
/// A version of what the player has explored, counted up so a fog picture always redraws. It belongs to the
/// maps feature and survives entering another world, so the count never goes backwards.
/// </summary>
public sealed class FogVersion
{
    /// <summary>The current version.</summary>
    public int Value { get; private set; }

    /// <summary>Advances to the next version, after the fog changed.</summary>
    /// <returns>The new version.</returns>
    public int Next() => ++Value;
}
