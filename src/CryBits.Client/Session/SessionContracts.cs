using CryBits.Core.Ids;

namespace CryBits.Client.Session;

/// <summary>The local player's identity as character select resolved it.</summary>
public sealed class ClientUiLocalPlayer
{
    /// <summary>The durable identity, or <see cref="EntityKey.Empty"/> before a character is chosen.</summary>
    public EntityKey Key { get; set; }

    /// <summary>The display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The level.</summary>
    public int Level { get; set; } = 1;

    /// <summary>The class definition identity, or empty.</summary>
    public string ClassId { get; set; } = string.Empty;
}
