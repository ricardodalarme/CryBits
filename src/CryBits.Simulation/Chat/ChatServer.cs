using CryBits.Contracts.Chat;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Chat;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class ChatServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<SendChat, ChatCommand>(static c =>
                new ChatCommand(c.Actor, c.Sequence, Sendable(c.Command.Channel), FixedString256.From(c.Command.Message), FixedString64.From(c.Command.TargetName)))
            .SendEvent<ChatMessageEvent, ChatLine>(ShowChat);
    }

    // A client never writes the system channel.
    private static ChatChannel Sendable(ChatChannel channel) => channel == ChatChannel.System
        ? throw new CommandValidationException(
            CommandRejectionReason.Unauthorized, "The system chat channel is written by the server only.")
        : channel;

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
