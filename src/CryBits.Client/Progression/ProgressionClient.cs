using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Progression;

namespace CryBits.Client.Progression;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class ProgressionClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .HandleEvent<ExperienceAwardedEvent>(
                static (award, events) =>
                    events.Publish(
                        ClientEvent.Experience(
                            (ulong)award.Tick.Value,
                            events.KeyOf(award.Entity),
                            (int)Math.Clamp(award.Amount, int.MinValue, int.MaxValue)
                        )
                    )
            )
            .HandleEvent<LevelUpEvent>(
                static (level, events) =>
                    events.Publish(
                        ClientEvent.LevelUp((ulong)level.Tick.Value, events.KeyOf(level.Entity), level.NewLevel)
                    )
            );
}
