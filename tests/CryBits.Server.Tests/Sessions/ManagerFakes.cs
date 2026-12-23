using System.Threading.Channels;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests;

internal sealed class FakeSessionChannel : ISessionChannel
{
    private readonly Channel<TransportReceiveResult> _received =
        Channel.CreateUnbounded<TransportReceiveResult>();

    public FakeSessionChannel(SessionId? id = null) => Id = id ?? new SessionId(Guid.CreateVersion7());

    public SessionId Id { get; }

    public TransportCapabilities Capabilities => TransportCapabilities.ReliableSnapshots;

    public bool IsTrustedLoopback => true;

    public ConnectionMetrics Metrics => default;

    public TransportCloseReason? CloseReason { get; private set; }

    public int CloseCount { get; private set; }

    public List<(ChannelKind Channel, byte[] Payload)> Sent { get; } = [];

    public ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
    {
        lock (Sent)
        {
            Sent.Add((options.Channel, payload.ToArray()));
        }

        return ValueTask.CompletedTask;
    }

    public async ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct)
    {
        try
        {
            return await _received.Reader.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return TransportReceiveResult.Fail(
                new TransportError(TransportErrorCode.Closed, "closed"));
        }
    }

    public ValueTask CloseAsync(TransportCloseReason reason)
    {
        CloseCount++;
        CloseReason = reason;
        _received.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => CloseAsync(TransportCloseReason.Normal);

    public void Push(ChannelKind channel, params byte[] payload) =>
        _received.Writer.TryWrite(TransportReceiveResult.Ok(channel, payload));

    public void Fail(TransportErrorCode code = TransportErrorCode.Closed)
    {
        _received.Writer.TryWrite(TransportReceiveResult.Fail(new TransportError(code, "failed")));
        _received.Writer.TryComplete();
    }
}

internal sealed class ScriptedTransportListener : ITransportListener
{
    private readonly Channel<ISessionChannel> _accepted = Channel.CreateUnbounded<ISessionChannel>();
    private Exception? _fault;

    public TransportAddress LocalAddress { get; } = new("127.0.0.1", 0);

    public int AcceptedCount { get; private set; }

    public async ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct)
    {
        var fault = Volatile.Read(ref _fault);
        if (fault is not null)
        {
            throw fault;
        }

        ISessionChannel channel;
        try
        {
            channel = await _accepted.Reader.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw Volatile.Read(ref _fault) ?? TransportException.Closed(TransportCloseReason.Normal);
        }

        AcceptedCount++;
        return channel;
    }

    public void Enqueue(ISessionChannel channel) => _accepted.Writer.TryWrite(channel);

    public void Fault(Exception exception)
    {
        Volatile.Write(ref _fault, exception);
        _accepted.Writer.TryComplete();
    }

    public ValueTask DisposeAsync()
    {
        _accepted.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}

internal sealed class TestSessionActorFactory : ISessionActorFactory
{
    public TestSessionActorFactory(
        FakeServerClock? clock = null,
        ISessionDrainSteps? drain = null,
        RecordingCommandSink? commands = null,
        int inboxCapacity = 8,
        int authenticatingTimeout = 10_000,
        CryBits.Server.World.IWorldEntryGate? gate = null,
        Func<int, ISessionDrainSteps>? drainFactory = null,
        AccountSessionGate? accountGate = null)
    {
        Clock = clock ?? new FakeServerClock();
        Drain = drain ?? new RecordingDrainSteps();
        Commands = commands ?? new RecordingCommandSink();
        InboxCapacity = inboxCapacity;
        AuthenticatingTimeout = authenticatingTimeout;
        Gate = gate ?? new FakeEntryGate { Baselines = { TestActorFactory.ZoneA } };
        DrainFactory = drainFactory;
        AccountGate = accountGate;
    }

    public FakeServerClock Clock { get; }

    public ISessionDrainSteps Drain { get; }

    public RecordingCommandSink Commands { get; }

    public int InboxCapacity { get; }

    public int AuthenticatingTimeout { get; }

    public CryBits.Server.World.IWorldEntryGate Gate { get; }

    public Func<int, ISessionDrainSteps>? DrainFactory { get; }

    public AccountSessionGate? AccountGate { get; }

    public List<SessionActor> Created { get; } = [];

    public SessionActor Create(ISessionChannel channel)
    {
        var actor = new SessionActor(
            channel.Id,
            Clock,
            new SessionFrames(new SessionChannelTransport(channel)),
            DrainFactory?.Invoke(Created.Count) ?? Drain,
            Commands,
            Gate,
            new CryBits.Server.Options.SessionTimeoutOptions
            {
                AuthenticatingMilliseconds = AuthenticatingTimeout,
            },
            InboxCapacity,
            accountGate: AccountGate);

        Created.Add(actor);
        return actor;
    }
}

internal sealed class CoordinatedDrainSteps : ISessionDrainSteps
{
    private readonly TaskCompletionSource _peerStarted;
    private readonly bool _waitsForPeer;

    public CoordinatedDrainSteps(TaskCompletionSource peerStarted, bool waitsForPeer)
    {
        _peerStarted = peerStarted;
        _waitsForPeer = waitsForPeer;
    }

    public bool ObservedPeer { get; private set; }

    public ValueTask StopCommandsAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public async ValueTask EnqueueCharacterSnapshotAsync(
        SessionDrainContext context,
        CancellationToken cancellationToken = default)
    {
        if (!_waitsForPeer)
        {
            _peerStarted.TrySetResult();
            return;
        }

        await _peerStarted.Task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        ObservedPeer = true;
    }

    public ValueTask ReleaseAliasesAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask LeavePartyAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask CancelTradeAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

internal sealed class ThrowingEntryGate : CryBits.Server.World.IWorldEntryGate
{
    public bool IsContentReady => true;

    public bool CanEnter(CryBits.Core.Ids.ZoneId zone) =>
        throw new InvalidOperationException("The entry gate faulted.");
}

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, string description, int timeoutMilliseconds = 5_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Timed out waiting for: " + description);
            }

            await Task.Delay(10, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }
}
