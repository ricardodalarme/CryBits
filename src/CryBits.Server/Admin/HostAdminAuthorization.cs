using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;

namespace CryBits.Server.Admin;

/// <summary>
/// Decides whether a requester may run an administrative command.
/// </summary>
/// <remarks>
/// The engine ships a host-only policy; a host that exposes administration over another channel replaces
/// this seam with its own permission check.
/// </remarks>
public interface IAdminAuthorization
{
    /// <summary>Authorizes one command.</summary>
    /// <param name="command">The command and its requester.</param>
    /// <param name="required">What the command needs; <see cref="AdminPermission.None"/> for an unknown one.</param>
    /// <returns>Success, or an <see cref="AdminErrors.Unauthorized"/> failure.</returns>
    Result Authorize(AdminCommand command, AdminPermission required);
}

/// <summary>
/// The default administrative policy: only the local host console may run commands.
/// </summary>
public sealed class HostAdminAuthorization : IAdminAuthorization
{
    /// <summary>The requester name the local host console uses.</summary>
    public const string HostRequester = "host";

    /// <summary>Whether a requester is the local host console.</summary>
    /// <param name="requestedBy">The requester name.</param>
    /// <returns><see langword="true"/> when it is the host console.</returns>
    public static bool IsHost(string? requestedBy) =>
        string.Equals(requestedBy, HostRequester, StringComparison.Ordinal);

    /// <inheritdoc />
    public Result Authorize(AdminCommand command, AdminPermission required)
    {
        ArgumentNullException.ThrowIfNull(command);
        return string.Equals(command.RequestedBy, HostRequester, StringComparison.Ordinal)
            ? Result.Ok()
            : Result.Fail(AdminErrors.UnauthorizedError(command.Name));
    }
}
