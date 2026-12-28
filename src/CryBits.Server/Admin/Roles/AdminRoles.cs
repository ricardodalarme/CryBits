using CryBits.Content.Definitions;
using CryBits.Core.Results;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Roles;

/// <summary>The administrative role an account holds.</summary>
/// <remarks>
/// The role is derived from the durable <c>Accounts.Access</c> column: zero is an ordinary player and
/// higher values grant progressively wider administrative permissions. The host console is always an
/// owner and never needs an account. When a game defines <c>staff_role</c> content, an assigned role
/// replaces these built-in levels for that account.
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

    /// <summary>Read the reports players have sent.</summary>
    ReadReports = 1024,

    /// <summary>Assign and revoke the staff roles of accounts.</summary>
    AssignRoles = 2048,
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

    private const AdminPermission OwnerRolePermissions =
        AdminRolePermissions | AdminPermission.ReadReports | AdminPermission.AssignRoles;

    /// <summary>Every permission the engine defines; the host and an owner hold all of them.</summary>
    public const AdminPermission All = OwnerRolePermissions;

    /// <summary>Resolves the role from a durable account access value.</summary>
    /// <param name="access">The durable account access value.</param>
    /// <returns>The corresponding role.</returns>
    public static AdminRole RoleFor(short access) =>
        access switch
        {
            <= 0 => AdminRole.Player,
            1 => AdminRole.Moderator,
            2 => AdminRole.Admin,
            _ => AdminRole.Owner,
        };

    /// <summary>Resolves the role from a session's byte-sized access level.</summary>
    /// <param name="accessLevel">The access level copied into the session.</param>
    /// <returns>The corresponding role.</returns>
    public static AdminRole RoleFor(byte accessLevel) =>
        accessLevel switch
        {
            0 => AdminRole.Player,
            1 => AdminRole.Moderator,
            2 => AdminRole.Admin,
            _ => AdminRole.Owner,
        };

    /// <summary>Returns the permissions a built-in role holds.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The permission flags.</returns>
    public static AdminPermission ForRole(AdminRole role) =>
        role switch
        {
            AdminRole.Moderator => ModeratorPermissions,
            AdminRole.Admin => AdminRolePermissions,
            AdminRole.Owner => OwnerRolePermissions,
            _ => AdminPermission.None,
        };

    /// <summary>Converts the rights of a content-defined staff role into permissions.</summary>
    /// <param name="rights">The role's rights.</param>
    /// <returns>The matching permissions.</returns>
    /// <remarks>The two flag sets carry the same bit for every right, so a content role and a built-in role compare directly.</remarks>
    public static AdminPermission ForRights(StaffRight rights) => (AdminPermission)(int)rights;

    /// <summary>Returns the rights a command's requester holds, preferring the resolved staff role.</summary>
    /// <param name="command">The command with its resolved rights when the service resolved them.</param>
    /// <returns>The requester's permission flags.</returns>
    public static AdminPermission RightsOf(AdminCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.ResolvedRights ?? ForRole(RoleFor(command.AccessLevel));
    }
}

/// <summary>
/// The role-based administrative policy: the host console is always allowed, and an authenticated
/// account must hold the role's permission for the command.
/// </summary>
public sealed class RoleAdminAuthorization : IAdminAuthorization
{
    /// <summary>The role reported for the local host console.</summary>
    public const AdminRole HostRole = AdminRole.Owner;

    private readonly ContentHost? _content;

    /// <summary>Creates the policy.</summary>
    /// <param name="content">The live content, used to localize refusals when available, or <see langword="null"/>.</param>
    public RoleAdminAuthorization(ContentHost? content = null)
    {
        _content = content;
    }

    /// <inheritdoc />
    public Result Authorize(AdminCommand command, AdminPermission required)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.Equals(command.RequestedBy, HostAdminAuthorization.HostRequester, StringComparison.Ordinal))
        {
            return Result.Ok();
        }

        if (required == AdminPermission.None)
        {
            // An unknown command is refused by the service as an unknown command, not by authorization:
            // an ordinary player must not learn whether a permission gate would have allowed it.
            return Result.Ok();
        }

        if (command.StaffRoleMissing)
        {
            return Result.Fail(AdminRefusals.MissingRole(command, _content?.Snapshot));
        }

        var held = AdminPermissions.RightsOf(command);
        if ((held & required) == required)
        {
            return Result.Ok();
        }

        return Result.Fail(AdminRefusals.MissingRight(command, required & ~held, _content?.Snapshot));
    }
}
