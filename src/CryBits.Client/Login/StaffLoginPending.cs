namespace CryBits.Client.Login;

/// <summary>A selected staff character waiting for the player's extra login confirmation.</summary>
/// <param name="CharacterId">The selected character identity.</param>
/// <param name="RoleName">The localized staff role name the player enters as.</param>
public sealed record StaffLoginPending(string CharacterId, string RoleName);
