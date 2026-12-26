using System.Runtime.CompilerServices;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>
/// One member of a party as pushed to the party's clients.
/// </summary>
/// <remarks>
/// Party membership is world-scoped and keyed by the durable <see cref="EntityKey"/>, so the roster entry
/// names the member by that key and carries the display and vitals the party window renders even when the
/// member is outside the observer's area of interest. The name is stored inline, so the event stays
/// unmanaged value data.
/// </remarks>
/// <param name="Member">The durable identity of the member.</param>
/// <param name="Name">The member's display name, or empty when it is not live.</param>
/// <param name="Hp">The member's current health, or zero when it is not live.</param>
/// <param name="MaxHp">The member's maximum health, or zero when it is not live.</param>
public readonly record struct PartyMemberState(EntityKey Member, FixedString64 Name, int Hp, int MaxHp);

/// <summary>The inline roster storage of a <see cref="Party.PartyRosterEvent"/>.</summary>
[InlineArray(Party.PartyRosterEvent.MaxMembers)]
public struct PartyMemberList
{
    private PartyMemberState _element0;
}
