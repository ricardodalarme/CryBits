using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Chat;

namespace CryBits.Client.Chat;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class ChatClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState(static () => new ChatMemory())
            .AddState<ChatLog>(context => new ChatLog(context.Changed))
            .HandleEvent<ChatLine>(
                static (line, events) =>
                    events.Publish(
                        new ChatRaised
                        {
                            ServerTick = (ulong)line.Tick.Value,
                            Subject = line.From.IsEmpty ? events.KeyOf(line.Sender) : line.From,
                            Channel = line.Channel,
                            Message = line.Message,
                            Command = line.Command,
                            FromName = line.FromName,
                            ToName = line.ToName,
                        }
                    )
            );
}
