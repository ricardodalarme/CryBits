using CryBits.Core.Results;

namespace CryBits.Server.Admin;

/// <summary>The administrative role an account holds.</summary>
/// <remarks>
/// The role is derived from the durable <c>Accounts.Access</c> column: zero is an ordinary player and
/// higher values grant progressively wider administrative permissions. The host console is always an
/// owner and never needs an account.
/// </remarks>
public enum AdminRole : byte
{
    /// <summary>An ordinary player with no administrative permission.</summary>
    Player = 0,

    /// <summary>Can moderate players in game: kick, mute, teleport and announce.</summary>
    Moderator = 1,

    /// <summary>Can also ban, unban, save all, reload content and reset accounts.</summary>
    Admin = 2,

    /// <summary>Has every administrative permission.</summary>
    Owner = 3,
}

/// <summary>The permissions an administrative command requires.</summary>
[Flags]
public enum AdminPermission
{
    /// <summary>No permission.</summary>
    None = 0,

    /// <summary>Read server status and session lists.</summary>
    ReadStatus = 1,

    /// <summary>Disconnect a player.</summary>
    Kick = 2,

    /// <summary>Ban or unban a player or address.</summary>
    Ban = 4,

    /// <summary>Mute or unmute a player's chat.</summary>
    Mute = 8,

    /// <summary>Move a player within or across zones.</summary>
    Teleport = 16,

    /// <summary>Send a server announcement to every player.</summary>
    Announce = 32,

    /// <summary>Flush every active character save.</summary>
    SaveAll = 64,

    /// <summary>Reload the live content bundle.</summary>
    ReloadContent = 128,

    /// <summary>Issue an account password reset token.</summary>
    ResetAccount = 256,

    /// <summary>Pause, step and seed a development server.</summary>
    Development = 512,
}

/// <summary>Maps roles to permissions and commanding names to the permission they require.</summary>
public static class AdminPermissions
{
    private const AdminPermission ModeratorPermissions =
        AdminPermission.ReadStatus
        | AdminPermission.Kick
        | AdminPermission.Mute
        | AdminPermission.Teleport
        | AdminPermission.Announce;

    private const AdminPermission AdminRolePermissions =
        ModeratorPermissions
        | AdminPermission.Ban
        | AdminPermission.SaveAll
        | AdminPermission.ReloadContent
        | AdminPermission.ResetAccount
        | AdminPermission.Development;

    /// <summary>Resolves the role from a durable account access value.</summary>
    /// <param name="access">The durable account access value.</param>
    /// <returns>The corresponding role.</returns>
    public static AdminRole RoleFor(short access) => access switch
    {
        <= 0 => AdminRole.Player,
        1 => AdminRole.Moderator,
        2 => AdminRole.Admin,
        _ => AdminRole.Owner,
    };

    /// <summary>Resolves the role from a session's byte-sized access level.</summary>
    /// <param name="accessLevel">The access level copied into the session.</param>
    /// <returns>The corresponding role.</returns>
    public static AdminRole RoleFor(byte accessLevel) => accessLevel switch
    {
        0 => AdminRole.Player,
        1 => AdminRole.Moderator,
        2 => AdminRole.Admin,
        _ => AdminRole.Owner,
    };

    /// <summary>Returns the permissions a role holds.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The permission flags.</returns>
    public static AdminPermission ForRole(AdminRole role) => role switch
    {
        AdminRole.Moderator => ModeratorPermissions,
        AdminRole.Admin or AdminRole.Owner => AdminRolePermissions,
        _ => AdminPermission.None,
    };

    /// <summary>Returns the permission a command requires.</summary>
    /// <param name="name">The command name.</param>
    /// <returns>The permission, or <see cref="AdminPermission.None"/> for an unknown command.</returns>
    public static AdminPermission RequiredFor(string name) =>
        name.Trim().ToLowerInvariant() switch
        {
            "status" or "sessions" => AdminPermission.ReadStatus,
            "kick" => AdminPermission.Kick,
            "ban" or "unban" => AdminPermission.Ban,
            "mute" or "unmute" => AdminPermission.Mute,
            "teleport" => AdminPermission.Teleport,
            "announce" => AdminPermission.Announce,
            "save-all" => AdminPermission.SaveAll,
            "reload-content" => AdminPermission.ReloadContent,
            "reset-account" => AdminPermission.ResetAccount,
            "pause" or "resume" or "step" or "seed" => AdminPermission.Development,
            _ => AdminPermission.None,
        };
}

/// <summary>
/// The role-based administrative policy: the host console is always allowed, and an authenticated
/// account must hold the role's permission for the command.
/// </summary>
public sealed class RoleAdminAuthorization : IAdminAuthorization
{
    /// <summary>The role reported for the local host console.</summary>
    public const AdminRole HostRole = AdminRole.Owner;

    /// <inheritdoc />
    public Result Authorize(AdminCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.Equals(command.RequestedBy, HostAdminAuthorization.HostRequester, StringComparison.Ordinal))
        {
            return Result.Ok();
        }

        AdminPermission required = AdminPermissions.RequiredFor(command.Name);
        if (required == AdminPermission.None)
        {
            // An unknown command is refused by the service as an unknown command, not by authorization:
            // an ordinary player must not learn whether a permission gate would have allowed it.
            return Result.Ok();
        }

        AdminRole role = AdminPermissions.RoleFor(command.AccessLevel);
        AdminPermission held = AdminPermissions.ForRole(role);
        return (held & required) == required
            ? Result.Ok()
            : Result.Fail(AdminErrors.UnauthorizedError(command.Name));
    }
}
