using CryBits.Contracts.Common;
using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Ingress;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Ticking;
using CryBits.Server.Ticking;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Game;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Ingress;

internal sealed class TestSessionManager : ISessionManager
{
    public List<SessionActor> Live { get; } = [];

    public int Count => Live.Count;

    public IReadOnlyCollection<SessionActor> Sessions => Live;

    public bool HasFaulted => false;

    public int FaultedSessions => 0;

    public bool TryGet(SessionId id, out SessionActor actor)
    {
        foreach (var candidate in Live)
        {
            if (candidate.Id == id)
            {
                actor = candidate;
                return true;
            }
        }

        actor = null!;
        return false;
    }

    public bool TryGetFrames(SessionId id, out ISessionFrames frames)
    {
        if (TryGet(id, out var actor))
        {
            frames = actor.Frames;
            return true;
        }

        frames = null!;
        return false;
    }

    public Task RunAsync(ITransportListener listener, CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask PollTimeoutsAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    public ValueTask StopAcceptingAsync() => ValueTask.CompletedTask;

    public Task StopIngressAsync(TimeSpan timeout, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

internal sealed class RecordingCommandDecoder : ICommandMessageDecoder
{
    public List<(SessionId SessionId, uint Sequence, EntityHandle Actor)> Frames { get; } = [];

    public CommandDecodeStatus Result { get; set; } = CommandDecodeStatus.Decoded;

    public Func<CommandFrame, CommandValidationException>? ThrowOnDecode { get; set; }

    public CommandPolicy Policy { get; set; }

    public CommandPolicy PolicyOf(in CommandFrame frame) => Policy;

    public CommandDecodeStatus Decode(in CommandFrame frame, CommandBuffer destination)
    {
        Frames.Add((frame.SessionId, frame.Sequence, frame.Actor));

        if (ThrowOnDecode is not null)
        {
            throw ThrowOnDecode(frame);
        }

        if (Result == CommandDecodeStatus.Decoded)
        {
            destination.Add(new TickProbe((int)frame.Sequence));
        }

        return Result;
    }
}

internal sealed class RecordingRejectionSink : ICommandRejectionSink
{
    public List<CommandRejectedEvent> Rejections { get; } = [];

    public void Reject(in CommandRejectedEvent rejection) => Rejections.Add(rejection);
}

internal static class IngressTestKit
{
    public static readonly EntityKey PlayerKey = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));

    public static ZoneState NewZone() => TickTestKit.NewZone(TestData.Zone.Value);

    public static ZoneTickPlan NewPlan(ZoneState zone) =>
        ZoneTickPlan.Create(zone, Array.Empty<SystemDescriptor>());

    public static ReadOnlyMemory<byte> FrameBytes(
        uint sequence,
        ushort messageId = MessageIds.ProtocolError,
        MessageChannel channel = MessageChannel.Commands,
        byte[]? payload = null)
    {
        var body = payload ?? [1, 2, 3];
        var writer = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            writer,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, channel, sequence, body),
            body);

        return writer.WrittenMemory;
    }

    public static SessionCommand Command(SessionId sessionId, uint sequence, ReadOnlyMemory<byte>? frame = null) =>
        new(sessionId, ChannelKind.Commands, sequence, frame ?? FrameBytes(sequence));

    /// <summary>
    /// Options that model the transitional command channel.
    /// </summary>
    /// <remarks>
    /// The current schema declares no gameplay command message, so the strict channel check would reject
    /// every frame the codec can encode before a test decoder could ever see one. Accept-path tests use this
    /// bridge; the default-options test covers the strict production check.
    /// </remarks>
    public static ServerIngressOptions Transitional => new() { RequireDeclaredCommandChannel = false };

    public static async Task<SessionActor> CreateActiveSessionAsync(
        SessionCommandQueue queue,
        ZoneId zone = default,
        EntityKey? key = null,
        SessionId? sessionId = null,
        CharacterRecord? record = null)
    {
        var gate = new FakeEntryGate { Baselines = { (zone.IsEmpty ? TestData.Zone : zone).Value } };
        var actor = new SessionActor(
            id: sessionId ?? new SessionId(Guid.CreateVersion7()),
            clock: new FakeServerClock(),
            frames: new SessionFrames(new RecordingTransport()),
            drainSteps: new RecordingDrainSteps(),
            commands: queue,
            entryGate: gate,
            timeouts: new SessionTimeoutOptions(),
            inboxCapacity: 16);

        record ??= TestData.Character();
        var spawn = CharacterStateMapper.ToSpawn(record, key ?? PlayerKey, accessLevel: 0);
        Assert.True(spawn.IsSuccess);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(record.AccountId));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(record.Id));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        Assert.True(await actor.AttachCharacterAsync(spawn.Value, TestContext.Current.CancellationToken));
        actor.TryEnqueue(new SessionMessage.ContentLoaded());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        actor.TryEnqueue(new SessionMessage.ZoneReadyReceived(new ZoneReady(record.State.Zone.Value, Guid.CreateVersion7())));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Active, actor.State);
        return actor;
    }
}
