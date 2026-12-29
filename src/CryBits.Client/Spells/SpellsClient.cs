using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Spells;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class SpellsClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .HandleEvent<SpellEvent>(
                static (spell, events) =>
                    events.Publish(
                        SpellRaised.Create(
                            (ulong)spell.Tick.Value,
                            events.KeyOf(spell.Caster),
                            events.KeyOf(spell.Target),
                            spell.SpellId.Value,
                            spell.Kind
                        )
                    )
            )
            .HandleClientEvent<SpellRaised>((spell, context) => context.Window<SpellBookWindow>().Read(spell));
}
