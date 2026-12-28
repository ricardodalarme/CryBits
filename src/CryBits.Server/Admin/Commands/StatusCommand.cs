using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Sessions;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Commands;

/// <summary>Reports sessions and content.</summary>
internal sealed class StatusCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;

    public StatusCommand(ISessionManager sessions, IWorldRuntime world)
    {
        _sessions = sessions;
        _world = world;
    }

    public override string Name => "status";

    public override AdminPermission Permission => AdminPermission.ReadStatus;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        Task.FromResult(Result<AdminResult>.Ok(Status()));

    private AdminResult Status()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sessions"] = _sessions.Count.ToString(CultureInfo.InvariantCulture),
            ["contentReady"] = _world.IsContentReady.ToString(CultureInfo.InvariantCulture),
            ["contentRevision"] = _world.ContentRevision.Value.ToString("D", CultureInfo.InvariantCulture),
        };

        return new AdminResult("Server status.", values);
    }
}
