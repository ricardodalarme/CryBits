using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Sessions;

namespace CryBits.Server.Admin.Commands;

/// <summary>Counts the sessions.</summary>
internal sealed class SessionsCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;

    public SessionsCommand(ISessionManager sessions)
    {
        _sessions = sessions;
    }

    public override string Name => "sessions";

    public override AdminPermission Permission => AdminPermission.ReadStatus;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        Task.FromResult(Result<AdminResult>.Ok(Sessions()));

    private AdminResult Sessions() =>
        new(
            $"{_sessions.Count} active session(s).",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["count"] = _sessions.Count.ToString(CultureInfo.InvariantCulture),
            }
        );
}
