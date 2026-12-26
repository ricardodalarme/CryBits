using CryBits.Gameplay.Shared.Chat;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Chat;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class ChatServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent<ChatMessageEvent, ChatLine>(ShowChat);
    }

    // A private, party or trade line never turns into a broadcast. Until the fact names the members of a
    // party or a trade, only its sender hears it.
    private static bool ShowChat(in ChatMessageEvent fact, IEventViewer viewer, out ChatLine line)
    {
        var addressed = fact.HasTarget
            || fact.Channel is ChatChannel.Private or ChatChannel.Party or ChatChannel.Trade;
        line = new ChatLine(fact.Sender, fact.Channel, fact.Message.ToString(), fact.Tick);
        return (!addressed || fact.Sender == viewer.Player || viewer.Is(fact.Target)) && viewer.Sees(fact.Sender);
    }
}
