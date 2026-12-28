using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Server.Accounts;
using CryBits.Server.Admin;
using CryBits.Server.Sessions;
using CryBits.Server.Setup;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Zones;

/// <summary>
/// Applies queued staff profile refreshes to online characters at the tick boundary.
/// </summary>
internal sealed class StaffProfileRefresher
{
    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly StaffProfileRefreshQueue _queue;
    private readonly ILogger _logger;

    internal StaffProfileRefresher(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        StaffProfileRefreshQueue queue,
        ILogger logger)
    {
        _sessions = sessions;
        _world = world;
        _content = content;
        _queue = queue;
        _logger = logger;
    }

    /// <summary>Applies every pending refresh and clears the queue.</summary>
    internal void Apply(CryBits.Core.Time.Tick tick)
    {
        StaffProfileRefreshRequest[] pending = _queue.Drain();
        if (pending.Length == 0)
        {
            return;
        }

        var content = _content.Snapshot;
        foreach (StaffProfileRefreshRequest request in pending)
        {
            StaffRoleDefinition? role = null;
            if (request.RoleId != Guid.Empty && content is not null)
            {
                role = FindRole(content, request.RoleId);
                if (role is null)
                {
                    _logger.LogWarning(
                        "Staff profile refresh for account {AccountId} at tick {Tick} could not find role {RoleId} in the live content; the staff look is cleared.",
                        request.AccountId,
                        tick.Value,
                        request.RoleId);
                }
            }

            foreach (SessionActor actor in _sessions.Sessions)
            {
                if (actor.AccountId != request.AccountId
                    || actor.HasDisconnected
                    || actor.State != SessionState.Active
                    || actor.SpawnHandle == EntityHandle.None
                    || _world.FindZone(actor.Observer.Zone) is not { } zone
                    || !zone.World.Entities.IsAlive(actor.SpawnHandle)
                    || !zone.World.Has<PlayerProfile>(actor.SpawnHandle))
                {
                    continue;
                }

                PlayerProfile current = zone.World.Read<PlayerProfile>(actor.SpawnHandle);
                PlayerProfile next = StaffRoleProfile.Apply(current, role);
                if (next == current)
                {
                    continue;
                }

                using var write = zone.World.Write<PlayerProfile>(actor.SpawnHandle);
                write.Value = next;
            }
        }
    }

    private static StaffRoleDefinition? FindRole(CryBits.Content.Catalogs.ContentSnapshot content, Guid roleId)
    {
        foreach (var definition in content.Definitions.StaffRoles.All)
        {
            if (definition.Id.Value == roleId)
            {
                return definition;
            }
        }

        return null;
    }
}
