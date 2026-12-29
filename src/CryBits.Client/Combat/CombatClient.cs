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
                        DamageRaised.Create(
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
                    events.Publish(SwungRaised.Create((ulong)swung.Tick.Value, events.KeyOf(swung.Attacker)))
            )
            .HandleEvent<EntityDiedEvent>(
                static (died, events) =>
                    events.Publish(
                        EntityDiedRaised.Create(
                            (ulong)died.Tick.Value,
                            events.KeyOf(died.Entity),
                            died.Killer is { } killer ? events.KeyOf(killer) : EntityKey.Empty
                        )
                    )
            )
            .HandleEvent<EntityRespawnedEvent>(static (_, _) => { })
            .HandleClientEvent<DamageRaised>(
                (damage, context) =>
                {
                    context.State<PlayerTarget>().Read(damage);
                    context.State<CombatState>().Read(damage);
                    context.Window<CombatLogWindow>().Read(damage);
                }
            )
            .HandleClientEvent<ReplicaResetRaised>(
                (_, context) =>
                {
                    context.State<PlayerTarget>().ResetFromReplica();
                    context.State<CombatState>().ResetFromReplica();
                }
            )
            .HandleClientEvent<EntityDiedRaised>(
                (died, context) =>
                {
                    context.State<PlayerTarget>().EntityDied(died);
                    context.State<CombatState>().EntityDied(died);
                }
            );
}
