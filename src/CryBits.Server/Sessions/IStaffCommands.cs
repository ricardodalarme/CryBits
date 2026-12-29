using CryBits.Networking.Messages;

namespace CryBits.Server.Sessions;

/// <summary>Runs the command a member of staff sent from their session.</summary>
public interface IStaffCommands
{
    /// <summary>Runs one command.</summary>
    /// <param name="request">The command as the client sent it.</param>
    /// <param name="requestedBy">Who is asking, as the audit trail names them.</param>
    /// <param name="accountId">The account of the requester.</param>
    /// <param name="accessLevel">The access level of the requester.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>What to answer the client.</returns>
    Task<StaffReply> ExecuteAsync(
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel,
        CancellationToken cancellationToken
    );
}

/// <summary>The answer to a staff command.</summary>
/// <param name="ErrorCode">Zero on success, otherwise the code the client is told.</param>
/// <param name="Message">The message the client is shown.</param>
/// <param name="Page">
/// The page of reports a successful reports request answers with, or <see langword="null"/> when there is none.
/// </param>
public readonly record struct StaffReply(ushort ErrorCode, string Message, AdminReportsPage? Page = null)
{
    /// <summary>The code a failed persistence read or write answers with.</summary>
    public const ushort PersistenceFailed = 5;
}

/// <summary>
/// Dispatches in-game staff commands to the bound administrative handler without coupling session creation to
/// the administrative graph.
/// </summary>
public sealed class StaffCommandDispatcher : IStaffCommands
{
    private IStaffCommands? _target;

    /// <summary>Binds the handler that executes staff commands.</summary>
    /// <param name="target">The command handler.</param>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    public void Bind(IStaffCommands target)
    {
        ArgumentNullException.ThrowIfNull(target);
        Volatile.Write(ref _target, target);
    }

    /// <inheritdoc />
    public Task<StaffReply> ExecuteAsync(
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel,
        CancellationToken cancellationToken
    )
    {
        var target = Volatile.Read(ref _target);
        return target is null
            ? Task.FromResult(new StaffReply(4, "Administration is not available on this server."))
            : target.ExecuteAsync(request, requestedBy, accountId, accessLevel, cancellationToken);
    }
}
