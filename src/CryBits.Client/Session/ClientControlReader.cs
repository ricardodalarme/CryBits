using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Events;
using CryBits.Contracts.Modules;
using CryBits.Contracts;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using System.Buffers;

namespace CryBits.Client.Session;

/// <summary>Turns the server's reliable messages into the client events the screens read.</summary>
public sealed class ClientControlReader
{
    private readonly ClientRuntime _runtime;
    private readonly ClientUiLocalPlayer _localPlayer;
    private readonly ActiveContent _activeContent;
    private readonly ClientModuleHost _modules;
    private readonly ClientFrameDecoder _decoder;
    private readonly ClientReplication _replication;
    private long _eventCount;

    internal ClientControlReader(
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ActiveContent activeContent,
        ClientModuleHost modules,
        ClientFrameDecoder decoder,
        ClientReplication replication)
    {
        _runtime = runtime;
        _localPlayer = localPlayer;
        _activeContent = activeContent;
        _modules = modules;
        _decoder = decoder;
        _replication = replication;
    }

    /// <summary>The number of control events published.</summary>
    public long EventCount => _eventCount;

    /// <summary>
    /// The last error the server reported in the live session, such as why it is about to close it. It is
    /// read before <see cref="LiveClientSession.DisconnectAsync"/>, which clears it.
    /// </summary>
    public ProtocolErrorCode? ServerError { get; private set; }

    internal void Apply(ClientInboundFrame frame)
    {
        switch (frame.MessageId)
        {
            case MessageIds.CommandRejected:
                if (_decoder.TryRead<CommandRejected>(frame, out CommandRejected rejection))
                {
                    _runtime.ApplyCommandRejection(
                        new CryBits.Contracts.Events.CommandRejectedEvent(
                            EntityHandle.None,
                            rejection.Sequence,
                            rejection.Reason,
                            new CryBits.Core.Time.Tick((long)rejection.Tick)));
                    _eventCount++;
                }

                break;

            case MessageIds.KeyframeResponse:
                {
                    KeyframeResponseReadResult keyframe =
                        KeyframeCodec.ReadResponse(new ReadOnlySequence<byte>(frame.Payload));

                    if (keyframe.Success && keyframe.Response.Payload.Length > 0)
                    {
                        _replication.ApplySnapshot(keyframe.Response.Payload, keyframeResponse: true);
                    }
                    else
                    {
                        _decoder.Fail();
                    }

                    break;
                }

            case MessageIds.ChatMessage:
                if (_decoder.TryRead<ChatMessage>(frame, out ChatMessage chat))
                {
                    _runtime.Publish(
                        ClientEvent.Chat(
                            chat.Tick,
                            KeyFor(chat.Sender),
                            chat.Channel,
                            chat.Message));
                    _eventCount++;
                }

                break;

            case MessageIds.EventCue:
                if (_decoder.TryRead<EventCue>(frame, out EventCue cue))
                {
                    _runtime.Publish(ClientEvent.EventCue(
                        cue.Tick,
                        KeyFor(cue.Entity),
                        cue.EventId,
                        cue.Page,
                        cue.Step,
                        cue.Values.Length == 0 ? [] : [.. cue.Values.Split(EventCue.Separator)]));
                    _eventCount++;
                }

                break;

            case MessageIds.ItemPickedUp:
                if (_decoder.TryRead<ItemPickedUp>(frame, out ItemPickedUp picked))
                {
                    _runtime.Publish(ClientEvent.PickUp(picked.Tick, KeyFor(picked.Entity)));
                    _eventCount++;
                }

                break;

            case MessageIds.VisualCue:
                if (_decoder.TryRead<VisualCue>(frame, out VisualCue visual))
                {
                    _runtime.Publish(ClientEvent.VisualCue(
                        visual.Tick,
                        visual.Entity == 0 ? EntityKey.Empty : KeyFor(visual.Entity),
                        new ContentId<VisualEffectDefinition>(visual.Visual),
                        new WorldPosition(visual.X, visual.Y),
                        visual.From == 0 ? EntityKey.Empty : KeyFor(visual.From),
                        visual.OnBlow,
                        visual.Swing));
                    _eventCount++;
                }

                break;

            case MessageIds.SpellNotice:
                if (_decoder.TryRead<SpellNotice>(frame, out SpellNotice spell))
                {
                    _runtime.Publish(
                        ClientEvent.Spell(
                            spell.Tick,
                            KeyFor(spell.Caster),
                            spell.Target == 0 ? EntityKey.Empty : KeyFor(spell.Target),
                            spell.SpellId,
                            (SpellEventKind)spell.Kind));
                    _eventCount++;
                }

                break;

            case MessageIds.DamageDealt:
                if (_decoder.TryRead<DamageDealt>(frame, out DamageDealt damage))
                {
                    _runtime.Publish(
                        ClientEvent.Damage(
                            damage.Tick,
                            KeyFor(damage.Attacker),
                            KeyFor(damage.Victim),
                            damage.Amount,
                            damage.Critical,
                            damage.Outcome,
                            damage.ShieldAbsorbed,
                            damage.Source));
                    _eventCount++;
                }

                break;

            case MessageIds.EntityDied:
                if (_decoder.TryRead<EntityDied>(frame, out EntityDied died))
                {
                    _runtime.Publish(
                        ClientEvent.EntityDied(
                            died.Tick,
                            KeyFor(died.Entity),
                            died.Killer is { } killer ? KeyFor(killer) : EntityKey.Empty));
                    _eventCount++;
                }

                break;

            case MessageIds.ExperienceAwarded:
                if (_decoder.TryRead<ExperienceAwarded>(frame, out ExperienceAwarded award))
                {
                    _runtime.Publish(
                        ClientEvent.Experience(
                            award.Tick,
                            KeyFor(award.Entity),
                            (int)Math.Clamp(award.Amount, int.MinValue, int.MaxValue)));
                    _eventCount++;
                }

                break;

            case MessageIds.LevelUp:
                if (_decoder.TryRead<LevelUp>(frame, out LevelUp level))
                {
                    _runtime.Publish(ClientEvent.LevelUp(level.Tick, KeyFor(level.Entity), level.NewLevel));
                    _eventCount++;
                }

                break;

            case MessageIds.PartyChanged:
                if (_decoder.TryRead<PartyChanged>(frame, out PartyChanged party))
                {
                    _runtime.Publish(
                        ClientEvent.Party(
                            party.Tick,
                            new EntityKey(party.Entity),
                            party.Kind,
                            new EntityKey(party.Leader)));
                    _eventCount++;
                }

                break;

            case MessageIds.PartyRoster:
                if (_decoder.TryRead<PartyRoster>(frame, out PartyRoster roster))
                {
                    var members = System.Collections.Immutable.ImmutableArray.CreateBuilder<ClientPartyMember>(
                        roster.Members.IsDefault ? 0 : roster.Members.Length);
                    if (!roster.Members.IsDefault)
                    {
                        for (var index = 0; index < roster.Members.Length; index++)
                        {
                            PartyMember member = roster.Members[index];
                            members.Add(new ClientPartyMember(
                                new EntityKey(member.Character),
                                member.Name ?? string.Empty,
                                member.Hp,
                                member.MaxHp));
                        }
                    }

                    _runtime.Publish(
                        ClientEvent.PartyRoster(
                            roster.Tick,
                            new EntityKey(roster.Leader),
                            members.ToImmutable()));
                    _eventCount++;
                }

                break;

            case MessageIds.MapExplored:
                if (_decoder.TryRead<MapExplored>(frame, out MapExplored explored))
                {
                    _runtime.Publish(ClientEvent.Explored(new MapId(explored.Map), explored.Chunks));
                }

                break;

            case MessageIds.MapMarks:
                if (_decoder.TryRead<MapMarks>(frame, out MapMarks marks))
                {
                    _runtime.Publish(ClientEvent.MapMarked(
                        marks.Tick,
                        new MapId(marks.Map),
                        marks.Marks.IsDefault ? [] : marks.Marks));
                    _eventCount++;
                }

                break;

            case MessageIds.TradeUpdated:
                if (_decoder.TryRead<TradeUpdated>(frame, out TradeUpdated tradeUpdate))
                {
                    var own = System.Collections.Immutable.ImmutableArray.CreateBuilder<ClientTradeOffer>(
                        tradeUpdate.OwnOffers.IsDefault ? 0 : tradeUpdate.OwnOffers.Length);
                    if (!tradeUpdate.OwnOffers.IsDefault)
                    {
                        for (var index = 0; index < tradeUpdate.OwnOffers.Length; index++)
                        {
                            TradeOfferSnapshot offer = tradeUpdate.OwnOffers[index];
                            own.Add(new ClientTradeOffer(
                                offer.InventorySlot,
                                new ContentId<ItemDefinition>(offer.Item),
                                offer.Amount));
                        }
                    }

                    var partner = System.Collections.Immutable.ImmutableArray.CreateBuilder<ClientTradeOffer>(
                        tradeUpdate.PartnerOffers.IsDefault ? 0 : tradeUpdate.PartnerOffers.Length);
                    if (!tradeUpdate.PartnerOffers.IsDefault)
                    {
                        for (var index = 0; index < tradeUpdate.PartnerOffers.Length; index++)
                        {
                            TradeOfferSnapshot offer = tradeUpdate.PartnerOffers[index];
                            partner.Add(new ClientTradeOffer(
                                offer.InventorySlot,
                                new ContentId<ItemDefinition>(offer.Item),
                                offer.Amount));
                        }
                    }

                    _runtime.Publish(
                        ClientEvent.TradeUpdated(
                            tradeUpdate.Tick,
                            _localPlayer.Key,
                            new EntityKey(tradeUpdate.Partner),
                            tradeUpdate.Change,
                            tradeUpdate.Version,
                            tradeUpdate.OwnConfirmed,
                            tradeUpdate.PartnerConfirmed,
                            own.ToImmutable(),
                            partner.ToImmutable()));
                    _eventCount++;
                }

                break;

            case MessageIds.TradeCommitted:
                if (_decoder.TryRead<TradeCommitted>(frame, out TradeCommitted trade))
                {
                    _runtime.Publish(
                        ClientEvent.Trade(trade.Tick, KeyFor(trade.A), KeyFor(trade.B)));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopOpened:
                if (_decoder.TryRead<ShopOpened>(frame, out ShopOpened opened))
                {
                    _runtime.Publish(ClientEvent.ShopOpened(opened.Tick, KeyFor(opened.Entity), new ContentId<ShopDefinition>(opened.Shop)));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopClosed:
                if (_decoder.TryRead<ShopClosed>(frame, out ShopClosed closed))
                {
                    _runtime.Publish(ClientEvent.ShopClosed(closed.Tick, KeyFor(closed.Entity)));
                    _eventCount++;
                }

                break;

            case MessageIds.DialogueShown:
                if (_decoder.TryRead<DialogueShown>(frame, out DialogueShown shown))
                {
                    _runtime.Publish(
                        ClientEvent.DialogueShown(
                            shown.Tick,
                            KeyFor(shown.Entity),
                            new ContentId<NpcDefinition>(shown.Speaker),
                            new ContentId<DialogueDefinition>(shown.Dialogue),
                            shown.Node,
                            shown.Choices));
                    _eventCount++;
                }

                break;

            case MessageIds.DialogueClosed:
                if (_decoder.TryRead<DialogueClosed>(frame, out DialogueClosed dialogueClosed))
                {
                    _runtime.Publish(ClientEvent.DialogueClosed(dialogueClosed.Tick, KeyFor(dialogueClosed.Entity)));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopPurchase:
                if (_decoder.TryRead<ShopPurchase>(frame, out ShopPurchase purchase))
                {
                    _runtime.Publish(
                        ClientEvent.Shop(
                            purchase.Tick,
                            KeyFor(purchase.Entity),
                            new ContentId<ItemDefinition>(purchase.Item),
                            purchase.Amount,
                            purchase.TotalPrice,
                            bought: true));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopSale:
                if (_decoder.TryRead<ShopSale>(frame, out ShopSale sale))
                {
                    _runtime.Publish(
                        ClientEvent.Shop(
                            sale.Tick,
                            KeyFor(sale.Entity),
                            new ContentId<ItemDefinition>(sale.Item),
                            sale.Amount,
                            sale.TotalPrice,
                            bought: false));
                    _eventCount++;
                }

                break;

            case MessageIds.AdminCommandResult:
                if (_decoder.TryRead<AdminCommandResult>(frame, out AdminCommandResult adminResult))
                {
                    var adminText = string.IsNullOrEmpty(adminResult.Message)
                        ? (adminResult.ErrorCode == 0
                            ? "Administrative command accepted."
                            : "Administrative command failed with code " + adminResult.ErrorCode + ".")
                        : adminResult.Message;
                    _runtime.Publish(
                        ClientEvent.Chat(
                            0,
                            EntityKey.Empty,
                            ChatChannel.System,
                            adminText));
                    _eventCount++;
                }

                break;

            case MessageIds.ProtocolError:
                if (_decoder.TryRead<ProtocolError>(frame, out ProtocolError error))
                {
                    ServerError = (ProtocolErrorCode)error.Code;
                    _runtime.Publish(
                        ClientEvent.Chat(
                            0,
                            EntityKey.Empty,
                            ChatChannel.System,
                            "The server reported protocol error " + error.Code + "."));
                    _eventCount++;
                }

                break;

            case MessageIds.ModuleEvent:
                if (_decoder.TryRead<ModuleEvent>(frame, out ModuleEvent module))
                {
                    if (module.Audience is not (ModuleEventAudience.Zone or ModuleEventAudience.Player))
                    {
                        _decoder.Fail();
                        break;
                    }

                    if (_modules.Events.TryDecode(module.Contract, module.Payload.Span, null, out object? decoded)
                        && decoded is not null)
                    {
                        var sink = new ModuleEventSink(
                            this,
                            module.Tick,
                            module.Audience == ModuleEventAudience.Player ? KeyFor(module.Target) : EntityKey.Empty);
                        try
                        {
                            if (!_modules.TryHandleEvent(decoded, sink))
                            {
                                sink.Log(decoded.ToString() ?? "Module event");
                            }
                        }
                        catch (Exception failure)
                        {
                            // A handler with a bad translated format must not end the game.
                            sink.Log($"A module could not show an event: {failure.Message}");
                        }

                        _eventCount++;
                    }
                    else
                    {
                        _decoder.Fail();
                    }
                }

                break;

            default:
                // Facts the UI does not model yet (item used/equipped/dropped, respawn) are ignored rather than failing the frame. The four social channels the shell
                // renders (damage, level-up, party, trade, shop) are mapped above.
                break;
        }
    }

    private sealed class ModuleEventSink(ClientControlReader reader, ulong tick, EntityKey subject) : IClientEventSink
    {
        public void Log(string message) =>
            reader._runtime.Publish(
                ClientEvent.Chat(tick, subject, ChatChannel.System, message));

        public string Text(LocalizationKey key) =>
            reader._activeContent.Snapshot?.Localization.Get(key) is { Length: > 0 } text ? text : key.Value;

        public string NameOf<T>(ContentId<T> id)
            where T : Definition<T> =>
            reader._activeContent.Snapshot?.Definitions.Get<T>().TryGet(id, out var definition) == true
                ? Text(definition.Name)
                : id.Value.ToString("D");
    }

    private EntityKey KeyFor(uint wireAlias) =>
        _runtime.Synchronizer.World.TryGet(new WireEntityId(wireAlias), out ReplicaEntity? entity)
            ? entity.Key
            : EntityKey.Empty;

    internal void ForgetError() => ServerError = null;
}
