using System.Globalization;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Sessions;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Commands;

/// <summary>Queues a move of a player to a tile.</summary>
internal sealed class TeleportCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;
    private readonly AdminPlayers _players;
    private readonly AdminTeleportQueue? _teleports;
    private readonly ContentHost? _content;
    private readonly IWorldRuntime _world;

    public TeleportCommand(
        ISessionManager sessions,
        AdminPlayers players,
        IWorldRuntime world,
        AdminTeleportQueue? teleports = null,
        ContentHost? content = null
    )
    {
        _sessions = sessions;
        _players = players;
        _teleports = teleports;
        _content = content;
        _world = world;
    }

    public override string Name => "teleport";

    public override AdminPermission Permission => AdminPermission.Teleport;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        TeleportAsync(command, cancellationToken);

    private async Task<Result<AdminResult>> TeleportAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (
            command.Arguments.Count != 4
            || string.IsNullOrWhiteSpace(command.Arguments[0])
            || !Guid.TryParse(command.Arguments[1], out var mapGuid)
            || mapGuid == Guid.Empty
            || !int.TryParse(command.Arguments[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(command.Arguments[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
            || x < 0
            || y < 0
        )
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError("Usage: teleport <player> <map> <x> <y>.")
            );
        }

        if (_teleports is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("The teleport queue is not configured."));
        }

        var mapId = new Core.Ids.MapId(mapGuid);
        var destinationScope = _players.CheckMapScope(command, mapId);
        if (destinationScope.IsFailure)
        {
            return Result<AdminResult>.Fail(destinationScope.Error);
        }

        var content = _content?.Snapshot;
        if (content is null || !content.Maps.TryGet(mapId, out var map))
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError($"The map '{mapGuid:D}' is not part of the live content.")
            );
        }

        var tile = new Core.Math.TilePosition(x, y);
        if (!map.Definition.Contains(tile))
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError($"The tile ({x}, {y}) is outside map '{mapGuid:D}'.")
            );
        }

        if (
            !FreeMovementKernel.Fits(
                new MapWalls(new MapCatalogCollision(content.Maps), mapId),
                tile.ToWorldCenter(),
                CharacterBody.Box
            )
        )
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError($"The destination tile ({x}, {y}) on map '{mapGuid:D}' is blocked.")
            );
        }

        if (_world.FindZone(map.Definition.Zone) is null)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.NotFoundError($"The zone '{map.Definition.Zone}' is not simulated.")
            );
        }

        var target = command.Arguments[0].Trim();
        var accountId = _players.FindOnlineAccountId(target);
        var queued = 0;

        foreach (var actor in _sessions.Sessions)
        {
            if (!AdminPlayers.MatchesPlayer(actor, target, accountId))
            {
                continue;
            }

            var scoped = _players.CheckMapScope(command, AdminPlayers.MapOf(actor));
            if (scoped.IsFailure)
            {
                return Result<AdminResult>.Fail(scoped.Error);
            }

            var ranked = await _players
                .CheckRankAsync(command, actor.AccountId, actor.AccessLevel, cancellationToken)
                .ConfigureAwait(false);
            if (ranked.IsFailure)
            {
                return Result<AdminResult>.Fail(ranked.Error);
            }
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (
                !AdminPlayers.MatchesPlayer(actor, target, accountId)
                || actor.CharacterId == Guid.Empty
                || actor.AccountId == Guid.Empty
                || actor.State != SessionState.Active
                || actor.HasDisconnected
            )
            {
                continue;
            }

            if (_teleports.TryEnqueue(new AdminTeleportRequest(actor.AccountId, actor.CharacterId, mapId, tile)))
            {
                queued++;
            }
        }

        if (queued == 0)
        {
            return Result<AdminResult>.Fail(AdminErrors.NotFoundError($"No active player matches '{target}'."));
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = target,
            ["map"] = mapGuid.ToString("D", CultureInfo.InvariantCulture),
            ["x"] = x.ToString(CultureInfo.InvariantCulture),
            ["y"] = y.ToString(CultureInfo.InvariantCulture),
            ["queued"] = queued.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminResult>.Ok(
            new AdminResult(
                $"Queued teleport of {queued} character(s) to map '{mapGuid:D}' at ({x}, {y}); it applies at the next tick.",
                values
            )
        );
    }
}
