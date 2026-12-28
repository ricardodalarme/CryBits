using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Gameplay.Shared.Characters;

namespace CryBits.Server.Accounts;

/// <summary>Projects a staff role definition onto the profile fields of a player character.</summary>
internal static class StaffRoleProfile
{
    /// <summary>The mark of a role, or the empty mark for no role.</summary>
    /// <param name="role">The role, or <see langword="null"/>.</param>
    /// <returns>The bounded mark.</returns>
    public static FixedString64 MarkOf(StaffRoleDefinition? role) =>
        role is null ? default : FixedString64.From(role.Mark);

    /// <summary>The name colour of a role, or zero for no role.</summary>
    /// <param name="role">The role, or <see langword="null"/>.</param>
    /// <returns>The colour as <c>0xFFRRGGBB</c>.</returns>
    public static uint ColorOf(StaffRoleDefinition? role) =>
        role is null
            ? 0u
            : (0xFFu << 24)
                | ((uint)role.Color.R << 16)
                | ((uint)role.Color.G << 8)
                | role.Color.B;

    /// <summary>The staff-character flags of a role, or none for no role.</summary>
    /// <param name="role">The role, or <see langword="null"/>.</param>
    /// <returns>The flags byte.</returns>
    public static byte FlagsOf(StaffRoleDefinition? role) =>
        role is null
            ? StaffCharacterFlags.None
            : (byte)((role.CannotTradeOrDrop ? StaffCharacterFlags.CannotTradeOrDrop : 0)
                | (role.HiddenFromRankings ? StaffCharacterFlags.HiddenFromRankings : 0));

    /// <summary>Applies a role's look and flags to a profile, keeping its identity and access level.</summary>
    /// <param name="profile">The profile to update.</param>
    /// <param name="role">The role to apply, or <see langword="null"/> to clear the staff look.</param>
    /// <returns>The updated profile.</returns>
    public static PlayerProfile Apply(PlayerProfile profile, StaffRoleDefinition? role) =>
        profile with
        {
            Mark = MarkOf(role),
            Color = ColorOf(role),
            StaffFlags = FlagsOf(role),
        };
}
