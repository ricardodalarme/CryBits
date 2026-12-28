using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.Party;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Spawning;

namespace CryBits.Client.Combat;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class CombatClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<PlayerTarget>(context => new PlayerTarget(context, context.State<PartyRoster>()))
            .AddState<CombatState>(context => new CombatState(context))
            .HandleEvent<DamageDealtEvent>(
                static (hit, events) =>
                    events.Publish(
                        ClientEvent.Damage(
                            (ulong)hit.Tick.Value,
                            events.KeyOf(hit.Attacker),
                            events.KeyOf(hit.Victim),
                            hit.Amount,
                            hit.Critical,
                            hit.Outcome,
                            hit.ShieldAbsorbed,
                            hit.Source
                        )
                    )
            )
            .HandleEvent<SwungEvent>(
                static (swung, events) =>
                    events.Publish(ClientEvent.Swung((ulong)swung.Tick.Value, events.KeyOf(swung.Attacker)))
            )
            .HandleEvent<EntityDiedEvent>(
                static (died, events) =>
                    events.Publish(
                        ClientEvent.EntityDied(
                            (ulong)died.Tick.Value,
                            events.KeyOf(died.Entity),
                            died.Killer is { } killer ? events.KeyOf(killer) : EntityKey.Empty
                        )
                    )
            )
            .HandleEvent<EntityRespawnedEvent>(static (_, _) => { });
}
