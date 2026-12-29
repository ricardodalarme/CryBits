using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Saving;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Roles;

/// <summary>The rights and identity of one requester or target of an administrative command.</summary>
/// <param name="Rights">The permission flags the role holds.</param>
/// <param name="RoleId">The content identity of the assigned role, or empty for a built-in level.</param>
/// <param name="MissingRole">Whether the account points at a role the live content no longer defines.</param>
/// <param name="IsOwner">Whether the identity holds every permission.</param>
/// <param name="MaxBanHours">The longest ban the role may issue, or <see langword="null"/> for unlimited.</param>
/// <param name="MaxMuteHours">The longest mute the role may issue, or <see langword="null"/> for unlimited.</param>
/// <param name="AllowedMaps">The maps the role may act on, or an empty list for every map.</param>
/// <param name="NeedsSecondStaff">Whether the strongest actions need a second member of staff.</param>
/// <param name="RequiresExtraLogin">Whether a character with the role must confirm again at login.</param>
/// <param name="CannotTradeOrDrop">Whether a character with the role cannot trade or drop to players.</param>
/// <param name="HiddenFromRankings">Whether a character with the role stays out of rankings.</param>
internal sealed record StaffResolution(
    AdminPermission Rights,
    Guid RoleId,
    bool MissingRole,
    bool IsOwner,
    int? MaxBanHours = null,
    int? MaxMuteHours = null,
    ImmutableArray<MapId> AllowedMaps = default,
    bool NeedsSecondStaff = false,
    bool RequiresExtraLogin = false,
    bool CannotTradeOrDrop = false,
    bool HiddenFromRankings = false
);

/// <summary>
/// Resolves the staff role of an account from the durable assignment and the live content, falling back to
/// the built-in account access level when the account has no assignment.
/// </summary>
internal sealed class StaffRoleResolver
{
    private readonly IPersistenceStoreFactory? _store;
    private readonly ContentHost? _content;

    public StaffRoleResolver(IPersistenceStoreFactory? store, ContentHost? content)
    {
        _store = store;
        _content = content;
    }

    /// <summary>The host console's resolution: every right, never missing.</summary>
    public static StaffResolution Host { get; } =
        new(AdminPermissions.All, Guid.Empty, MissingRole: false, IsOwner: true);

    /// <summary>The resolution of an account with no staff role assignment, from its built-in access level.</summary>
    /// <param name="fallbackAccessLevel">The access level copied into the session or stored on the account.</param>
    /// <returns>The built-in resolution.</returns>
    public static StaffResolution BuiltIn(byte fallbackAccessLevel)
    {
        var role = AdminPermissions.RoleFor(fallbackAccessLevel);
        return new StaffResolution(
            AdminPermissions.ForRole(role),
            Guid.Empty,
            MissingRole: false,
            IsOwner: role == AdminRole.Owner
        );
    }

    /// <summary>Resolves the rights for an account, or its built-in level when it has no staff role assignment.</summary>
    /// <param name="accountId">The account identity, or empty when the requester is not an account.</param>
    /// <param name="fallbackAccessLevel">The access level copied into the session or stored on the account.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The resolution, or a persistence failure.</returns>
    public async Task<Result<StaffResolution>> ResolveAsync(
        Guid accountId,
        byte fallbackAccessLevel,
        CancellationToken cancellationToken
    )
    {
        if (_store is null || accountId == Guid.Empty)
        {
            return Result<StaffResolution>.Ok(BuiltIn(fallbackAccessLevel));
        }

        await using var scope = await _store.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var assignment = await scope.StaffRoles.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (assignment.IsFailure)
        {
            if (assignment.Error.Code == PersistenceErrors.NotFound)
            {
                return Result<StaffResolution>.Ok(BuiltIn(fallbackAccessLevel));
            }

            return Result<StaffResolution>.Fail(
                AdminErrors.PersistenceFailedError(
                    $"The staff role of account {accountId} could not be read: {assignment.Error.Code}."
                )
            );
        }

        var content = _content?.Snapshot;
        StaffRoleDefinition? role = null;
        if (content is not null)
        {
            foreach (var definition in content.Definitions.StaffRoles.All)
            {
                if (definition.Id.Value == assignment.Value.RoleId)
                {
                    role = definition;
                    break;
                }
            }
        }

        if (role is null)
        {
            return Result<StaffResolution>.Ok(
                new StaffResolution(AdminPermission.None, assignment.Value.RoleId, MissingRole: true, IsOwner: false)
            );
        }

        var rights = AdminPermissions.ForRights(role.Rights);
        return Result<StaffResolution>.Ok(
            new StaffResolution(
                rights,
                role.Id.Value,
                MissingRole: false,
                IsOwner: (rights & AdminPermissions.All) == AdminPermissions.All,
                role.MaxBanHours,
                role.MaxMuteHours,
                role.AllowedMaps,
                role.NeedsSecondStaff,
                role.ExtraLoginStep,
                role.CannotTradeOrDrop,
                role.HiddenFromRankings
            )
        );
    }
}
