namespace CryBits.Server.Zones;

/// <summary>One queued request to refresh the online profile of an account after a staff role change.</summary>
/// <param name="AccountId">The account whose characters need the new role look.</param>
/// <param name="RoleId">The content role identity, or <see cref="Guid.Empty"/> when the role was revoked.</param>
public readonly record struct StaffProfileRefreshRequest(Guid AccountId, Guid RoleId);
