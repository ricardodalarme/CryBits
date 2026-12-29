using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Ai;

/// <summary>
/// The server-side state of a non-player character.
/// </summary>
/// <remarks>
/// <para>
/// Clients receive only <see cref="Definition"/>: the target handle and spawn timers stay on the server. <see cref="EntityHandle.None"/> is the explicit "no target" sentinel: construct the
/// component with it instead of relying on <c>default</c>.
/// </para>
/// <para>
/// A default handle is <c>(0, 0)</c>, which is a valid entity slot, not <see cref="EntityHandle.None"/>.
/// Always test <see cref="HasTarget"/> instead of comparing <see cref="Target"/> with
/// <c>default</c>; a default-constructed component reports a target even though no system assigned one.
/// </para>
/// </remarks>
/// <param name="Definition">The NPC definition the entity was spawned from.</param>
/// <param name="Target">The entity this NPC currently focuses, or <see cref="EntityHandle.None"/>.</param>
/// <param name="SpawnIndex">The spawn point index this NPC belongs to, or a negative value when it is not spawned.</param>
/// <param name="RespawnTick">The tick at which the spawn point may respawn this NPC, or zero when it does not respawn.</param>
[Component("rpg.npc", SeenBy = Audience.Everyone)]
public readonly record struct NpcState(
    ContentId<NpcDefinition> Definition,
    EntityHandle Target,
    int SpawnIndex,
    long RespawnTick
) : IClientForm<NpcState>
{
    /// <summary>Clients learn only which NPC it is.</summary>
    public static NpcState ForClients(NpcState value) => new(value.Definition, EntityHandle.None, -1, 0);

    /// <summary>Gets a value indicating whether this NPC currently has a target.</summary>
    /// <remarks>
    /// This is the only correct "has a target" test: <c>default(EntityHandle)</c> is a valid handle, so a
    /// default-constructed component is not target-free.
    /// </remarks>
    public bool HasTarget => !Target.IsNone;
}
