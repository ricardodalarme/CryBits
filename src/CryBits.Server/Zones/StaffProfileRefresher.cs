using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Server.Accounts.Characters;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Zones;

/// <summary>
/// Applies queued staff profile refreshes to online characters at the tick boundary.
/// </summary>
internal sealed class StaffProfileRefresher
{
    private readonly IZonePlayers _players;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly StaffProfileRefreshQueue _queue;
    private readonly ILogger _logger;
    private readonly List<(ZoneId Zone, EntityHandle Handle)> _playingScratch = [];

    internal StaffProfileRefresher(
        IZonePlayers players,
        IWorldRuntime world,
        IContentReadiness content,
        StaffProfileRefreshQueue queue,
        ILogger logger
    )
    {
        _players = players;
        _world = world;
        _content = content;
        _queue = queue;
        _logger = logger;
    }

    /// <summary>Applies every pending refresh and clears the queue.</summary>
    internal void Apply(Core.Time.Tick tick)
    {
        var pending = _queue.Drain();
        if (pending.Length == 0)
        {
            return;
        }

        var content = _content.Snapshot;
        foreach (var request in pending)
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
                        request.RoleId
                    );
                }
            }

            _playingScratch.Clear();
            _players.CollectPlaying(request.AccountId, _playingScratch);
            foreach (var (zoneId, handle) in _playingScratch)
            {
                if (
                    _world.FindZone(zoneId) is not { } zone
                    || !zone.World.Entities.IsAlive(handle)
                    || !zone.World.Has<PlayerProfile>(handle)
                )
                {
                    continue;
                }

                var current = zone.World.Read<PlayerProfile>(handle);
                var next = StaffRoleProfile.Apply(current, role);
                if (next == current)
                {
                    continue;
                }

                using var write = zone.World.Write<PlayerProfile>(handle);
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
