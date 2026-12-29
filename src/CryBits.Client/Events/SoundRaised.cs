using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>A module asks for a sound, because of an event of its own.</summary>
public sealed record SoundRaised : ClientEvent
{
    /// <summary>The sound asset to play.</summary>
    public required AssetId Sound { get; init; }
}
