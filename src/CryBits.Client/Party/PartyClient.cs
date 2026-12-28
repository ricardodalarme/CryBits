using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Client.Party;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class PartyClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .HandleEvent<PartyChangedEvent>(
                static (change, events) =>
                    events.Publish(
                        ClientEvent.Party((ulong)change.Tick.Value, change.Entity, change.Kind, change.Leader)
                    )
            )
            .HandleEvent<PartyRosterNotice>(
                static (roster, events) =>
                    events.Publish(
                        ClientEvent.PartyRoster(
                            (ulong)roster.Tick.Value,
                            roster.Leader,
                            [
                                .. roster.Members.Select(static m => new ClientPartyMember(
                                    m.Character,
                                    m.Name,
                                    m.Hp,
                                    m.MaxHp
                                )),
                            ]
                        )
                    )
            );
}
