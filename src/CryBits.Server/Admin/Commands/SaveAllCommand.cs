using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;

namespace CryBits.Server.Admin.Commands;

/// <summary>Saves every character in the world.</summary>
internal sealed class SaveAllCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;
    private readonly TickCharacterPersistence? _tickPersistence;

    public SaveAllCommand(ISessionManager sessions, TickCharacterPersistence? tickPersistence)
    {
        _sessions = sessions;
        _tickPersistence = tickPersistence;
    }

    public override string Name => "save-all";

    public override AdminPermission Permission => AdminPermission.SaveAll;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        SaveAllAsync(cancellationToken);

    private static readonly TimeSpan SaveAllTimeout = TimeSpan.FromSeconds(5);

    private async Task<Result<AdminResult>> SaveAllAsync(CancellationToken cancellationToken)
    {
        if (_tickPersistence is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.UnavailableError("Character persistence is not configured."));
        }

        var snapshots = new List<SessionCharacter>();
        var seen = new HashSet<Guid>();

        foreach (var actor in _sessions.Sessions)
        {
            var character = actor.Character;
            if (
                character is null
                || actor.State is SessionState.Closed or SessionState.Draining
                || actor.HasDisconnected
                || !seen.Add(character.Spawn.CharacterId)
            )
            {
                continue;
            }

            snapshots.Add(character);
        }

        if (snapshots.Count == 0)
        {
            return Result<AdminResult>.Ok(
                new AdminResult(
                    "No active characters to save.",
                    new Dictionary<string, string>(StringComparer.Ordinal) { ["requested"] = "0", ["rejected"] = "0" }
                )
            );
        }

        var saved = await _tickPersistence
            .SaveAllAsync(snapshots, SaveAllTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (!saved.Flushed)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.SaveFailedError(
                    $"Saved {saved.Requested - saved.Rejected} of {saved.Requested} character snapshot(s) before the deadline; {saved.Pending} still pending."
                )
            );
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["requested"] = saved.Requested.ToString(CultureInfo.InvariantCulture),
            ["rejected"] = saved.Rejected.ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminResult>.Ok(
            new AdminResult($"Saved {saved.Requested - saved.Rejected} character snapshot(s).", values)
        );
    }
}
