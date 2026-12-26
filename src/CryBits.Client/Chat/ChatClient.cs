using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Chat;

namespace CryBits.Client.Chat;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class ChatClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) => client
        .HandleEvent<ChatLine>(static (line, events) => events.Publish(ClientEvent.Chat(
            (ulong)line.Tick.Value, events.KeyOf(line.Sender), line.Channel, line.Message)));
}
