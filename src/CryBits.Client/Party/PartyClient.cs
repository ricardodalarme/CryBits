using CryBits.Client.Modules;
using CryBits.Client.Social;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Client.Party;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class PartyClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<PartyRoster>(context => new PartyRoster(context))
            .AddState<PartyState>(context => new PartyState(context, context.State<PlayerNames>()))
            .HandleEvent<PartyChangedEvent>(
                static (change, events) =>
                    events.Publish(
                        PartyRaised.Create((ulong)change.Tick.Value, change.Entity, change.Kind, change.Leader)
                    )
            )
            .HandleEvent<PartyRosterNotice>(
                static (roster, events) =>
                    events.Publish(
                        PartyRosterRaised.Create(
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
            )
            .HandleClientEvent<PartyRaised>(
                (party, context) =>
                {
                    context.State<PartyRoster>().Read(party);
                    context.State<PartyState>().Read(party);
                }
            )
            .HandleClientEvent<PartyRosterRaised>(
                (roster, context) =>
                {
                    context.State<PartyRoster>().Read(roster);
                    context.State<PartyState>().Read(roster);
                }
            );
}
