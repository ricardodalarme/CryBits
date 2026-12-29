using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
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
            .AddSystem(services => new ChatSystem(
                ZoneServiceLookup.Optional<IChatModerationQuery>(services),
                ZoneServiceLookup.Optional<IChatRoutingQuery>(services),
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Optional<PartyRegistry>(services),
                ZoneServiceLookup.Optional<IGameDay>(services),
                ZoneServiceLookup.Optional<ChatCooldownStore>(services)
            ))
            .AddSystem(services => new EmoteSystem(
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<IGameDay>(services)
            ))
            .SendEvent<ChatMessageEvent, ChatLine>(ShowChat);
    }

    // A line for one player never turns into a broadcast. A party or trade line is one fact for each member.
    private static bool ShowChat(in ChatMessageEvent fact, IEventViewer viewer, out ChatLine line)
    {
        var seen = viewer.Sees(fact.Sender);
        line = new ChatLine(
            seen ? fact.Sender : EntityHandle.None,
            fact.Channel,
            fact.Message.ToString(),
            fact.Tick,
            fact.Command.ToString(),
            fact.From,
            fact.FromName.ToString(),
            fact.ToName.ToString()
        );
        var own = !fact.Sender.IsNone && fact.Sender == viewer.Player;
        return fact.Channel switch
        {
            ChatChannel.Private => viewer.Is(fact.Target) || viewer.Is(fact.From) || own,
            // Without a party or a trade known to the server only the writer hears the line.
            ChatChannel.Party or ChatChannel.Trade => fact.HasTarget ? viewer.Is(fact.Target) : own,
            ChatChannel.System => fact.HasTarget ? viewer.Is(fact.Target) || own : seen,
            ChatChannel.Local => seen,
            _ => true,
        };
    }
}
