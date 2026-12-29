using CryBits.Content.Definitions.Cutscenes;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Cutscenes;

/// <summary>
/// The cutscene a player is watching. While it is there they stand still and cannot act, and unless it is one
/// that ends when they are hit, nothing can hurt them.
/// </summary>
/// <param name="Cutscene">The scene, or empty for none.</param>
/// <param name="Starter">The player whose event started it; the event waits for everyone it brought along.</param>
/// <param name="Started">The tick it started.</param>
/// <param name="Map">The map it plays on; leaving it ends the scene.</param>
[Component("rpg.cutscene", SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly record struct CutsceneWatch(
    ContentId<CutsceneDefinition> Cutscene,
    EntityKey Starter,
    Tick Started,
    MapId Map
)
{
    /// <summary>Whether a scene is playing.</summary>
    public bool IsWatching => !Cutscene.IsEmpty;

    /// <summary>Whether the watcher can be attacked, and the scene ends if they are hit.</summary>
    public bool Exposed { get; init; }

    /// <summary>The health of an exposed watcher; less than this means they were hit.</summary>
    public int Health { get; init; }

    /// <summary>Whether this watcher asked to skip a scene that takes a vote.</summary>
    public bool Voted { get; init; }

    /// <summary>How many watchers asked to skip.</summary>
    public byte Votes { get; init; }

    /// <summary>How many are watching together, when skipping takes a vote; otherwise zero.</summary>
    public byte Voters { get; init; }
}
