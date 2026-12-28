using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Chat;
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

            case MessageIds.ServerNotice:
                if (_decoder.TryRead<ServerNotice>(frame, out ServerNotice notice))
                {
                    _runtime.Publish(ClientEvent.Chat(0, EntityKey.Empty, ChatChannel.System, notice.Message));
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

            case MessageIds.AdminReportsPage:
                if (_decoder.TryRead<AdminReportsPage>(frame, out AdminReportsPage reportsPage))
                {
                    if (reportsPage.Reports.Length == 0)
                    {
                        _runtime.Publish(
                            ClientEvent.Chat(
                                0,
                                EntityKey.Empty,
                                ChatChannel.System,
                                $"Reports page {reportsPage.Page} has no reports ({reportsPage.Total} total)."));
                    }
                    else
                    {
                        foreach (ReportEntry report in reportsPage.Reports)
                        {
                            _runtime.Publish(
                                ClientEvent.Chat(
                                    0,
                                    EntityKey.Empty,
                                    ChatChannel.System,
                                    $"#{report.Number} {report.Target}: {report.Reason}"));
                        }
                    }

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
                        // Prediction has to drop what was refused, before any screen hears of it.
                        if (decoded is CommandRejectedEvent rejected)
                        {
                            _runtime.ApplyCommandRejection(rejected with { Actor = EntityHandle.None });
                        }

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

                        foreach (var sound in _modules.Bridge.EventSounds(decoded))
                        {
                            _runtime.Publish(new SoundRaised { ServerTick = module.Tick, Sound = sound });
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
                break;
        }
    }

    private sealed class ModuleEventSink(ClientControlReader reader, ulong tick, EntityKey subject) : IClientEventSink
    {
        public EntityKey KeyOf(EntityHandle entity) => entity.IsNone ? EntityKey.Empty : reader.KeyFor(entity.Index);

        public void Publish(ClientEvent raised) => reader._runtime.Publish(raised);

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
