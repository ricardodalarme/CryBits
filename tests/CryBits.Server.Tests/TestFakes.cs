using System.ComponentModel;
using CryBits.Core.Ids;
using CryBits.Net.Abstractions;
using CryBits.Server.Characters;
using CryBits.Server.Sessions;
using CryBits.Server.World;

namespace CryBits.Server.Tests;

internal sealed class FakeServerClock : IServerClock
{
    public long Now { get; set; } = 1_000;

    public long NowMilliseconds => Now;

    public void Advance(long milliseconds) => Now += milliseconds;
}

internal sealed class RecordingTransport : ISessionTransport
{
    private readonly List<string>? _order;

    public RecordingTransport(List<string>? order = null) => _order = order;

    public List<(ChannelKind Channel, DeliveryMode Delivery, byte[] Payload)> Sent { get; } = [];

    public List<SessionCloseReason> Closes { get; } = [];

    /// <summary>
    /// The behaviour of the next sends instead of an immediate completion, or <see langword="null"/> for the
    /// default success. A test installs a failing or pending behaviour to exercise the outbound-lane fault
    /// classification; the payload is recorded before the behaviour runs, so a delivery attempt is visible.
    /// The channel lets a test fail one lane and leave the others intact.
    /// </summary>
    public Func<ChannelKind, ValueTask>? SendBehavior { get; set; }

    /// <summary>Observes the server at the moment it closes the transport.</summary>
    public Action? Closing { get; set; }

    public ValueTask SendAsync(
        ReadOnlyMemory<byte> payload,
        ChannelKind channel,
        DeliveryMode delivery,
        CancellationToken cancellationToken = default)
    {
        Sent.Add((channel, delivery, payload.ToArray()));

        return SendBehavior is null ? ValueTask.CompletedTask : SendBehavior(channel);
    }

    public ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default)
    {
        Closes.Add(reason);
        _order?.Add("transport");
        Closing?.Invoke();
        return ValueTask.CompletedTask;
    }
}

internal sealed class RecordingDrainSteps : ISessionDrainSteps
{
    public List<string>? Order { get; init; }

    public List<string> Steps { get; } = [];

    private void Record(string step)
    {
        Steps.Add(step);
        Order?.Add(step);
    }

    public CharacterSnapshot? Enqueued { get; private set; }

    public ValueTask StopCommandsAsync(SessionDrainContext context, CancellationToken cancellationToken = default)
    {
        Record("stop");
        return ValueTask.CompletedTask;
    }

    public ValueTask EnqueueCharacterSnapshotAsync(SessionDrainContext context, CancellationToken cancellationToken = default)
    {
        Record("enqueue");
        Enqueued = context.Character;
        return ValueTask.CompletedTask;
    }

    public ValueTask ReleaseAliasesAsync(SessionDrainContext context, CancellationToken cancellationToken = default)
    {
        Record("release");
        return ValueTask.CompletedTask;
    }

    public ValueTask LeavePartyAsync(SessionDrainContext context, CancellationToken cancellationToken = default)
    {
        Record("party");
        return ValueTask.CompletedTask;
    }

    public ValueTask CancelTradeAsync(SessionDrainContext context, CancellationToken cancellationToken = default)
    {
        Record("trade");
        return ValueTask.CompletedTask;
    }
}

internal sealed class BlockingDrainSteps : ISessionDrainSteps
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool StepCancelled { get; private set; }

    public ValueTask StopCommandsAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public async ValueTask EnqueueCharacterSnapshotAsync(
        SessionDrainContext context,
        CancellationToken cancellationToken = default)
    {
        Started.TrySetResult();
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            StepCancelled = true;
            throw;
        }
    }

    public ValueTask ReleaseAliasesAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask LeavePartyAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask CancelTradeAsync(SessionDrainContext context, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

internal sealed class RecordingCommandSink : ISessionCommandSink
{
    public List<SessionCommand> Commands { get; } = [];

    public bool Accept { get; set; } = true;

    public bool TryEnqueue(in SessionCommand command)
    {
        if (!Accept)
        {
            return false;
        }

        Commands.Add(command);
        return true;
    }
}

internal sealed class FakeEntryGate : IWorldEntryGate
{
    public bool IsContentReady { get; set; } = true;

    public HashSet<Guid> Baselines { get; } = [];

    public bool CanEnter(ZoneId zone) => IsContentReady && Baselines.Contains(zone.Value);
}

internal sealed class FakeSessionManager : ISessionManager
{
    private readonly List<string>? _order;

    public FakeSessionManager(List<string>? order = null) => _order = order;

    public List<string> Calls { get; } = [];

    public int Count => 0;

    public IReadOnlyCollection<SessionActor> Sessions => [];

    public bool HasFaulted { get; set; }

    public int FaultedSessions { get; set; }

    public bool TryGet(SessionId id, out SessionActor actor)
    {
        actor = null!;
        return false;
    }

    public bool TryGetFrames(SessionId id, out ISessionFrames frames)
    {
        frames = null!;
        return false;
    }

    public Task RunAsync(ITransportListener listener, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public ValueTask PollTimeoutsAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    public ValueTask StopAcceptingAsync()
    {
        Calls.Add("accepting");
        _order?.Add("accepting");
        return ValueTask.CompletedTask;
    }

    public Task StopIngressAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Calls.Add("ingress");
        _order?.Add("ingress");
        return Task.CompletedTask;
    }
}

internal sealed class FakeTransportListener : ITransportListener
{
    public TransportAddress LocalAddress { get; } = new("127.0.0.1", 0);

    public ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct) =>
        throw new NotSupportedException("The fake listener is not driven by a test.");

    public FakeTransportListener(List<string>? order = null) => _order = order;

    private readonly List<string>? _order;

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        _order?.Add("transport");
        return ValueTask.CompletedTask;
    }

    public bool Disposed { get; private set; }
}

internal sealed class FakeTransportFactory : CryBits.Server.Composition.IServerTransportFactory
{
    public FakeTransportFactory(List<string>? order = null) => Listener = new FakeTransportListener(order);

    public FakeTransportListener Listener { get; }

    public ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<ITransportListener>(Listener);
}

internal sealed class RecordingSnapshotService : Snapshots.ISnapshotService
{
    private readonly List<string>? _order;

    public RecordingSnapshotService(List<string>? order = null) => _order = order;

    public List<string> Calls { get; } = [];

    public bool HasBaseline(ZoneId zone) => true;

    public void MarkBaseline(ZoneId zone)
    {
    }

    public ValueTask DrainAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("snapshots");
        _order?.Add("snapshots");
        return ValueTask.CompletedTask;
    }

    public void Release(ZoneId zone)
    {
    }
}

internal sealed class RecordingWorldRuntime : IWorldRuntime
{
    private readonly List<string>? _order;

    public RecordingWorldRuntime(List<string>? order = null) => _order = order;

    public List<string> Calls { get; } = [];

    public bool IsContentReady => true;

    public ContentRevision ContentRevision => new(Guid.CreateVersion7());

    public Simulation.Zones.ZoneState? FindZone(ZoneId zone) => null;

    public Simulation.Zones.ZoneState CreateZone(ZoneId zone, ulong worldSeed = 0) =>
        throw new NotSupportedException("The recording world runtime simulates no zone.");

    public Simulation.Zones.ZoneState AdoptZone(Simulation.Zones.ZoneState zone) => zone;

    public bool IsZoneReady(ZoneId zone) => true;

    public ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("zones");
        _order?.Add("zones");
        return ValueTask.CompletedTask;
    }
}

internal sealed class RecordingPersistenceWorker : Persistence.ICharacterPersistenceWorker
{
    private readonly List<string>? _order;

    public RecordingPersistenceWorker(List<string>? order = null) => _order = order;

    public List<string> Calls { get; } = [];

    public int SavedCount => 0;

    public int FailedCount { get; private set; }

    public int FlushCount { get; private set; }

    public bool FlushResult { get; set; } = true;

    public bool ThrowOnFlush { get; set; }

    public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public bool TryEnqueue(CryBits.Persistence.Models.CharacterRecord record, bool disconnectPriority) => true;

    public bool TryEnqueueTrade(
        CryBits.Persistence.Models.CharacterRecord first,
        CryBits.Persistence.Models.CharacterRecord second,
        string tradeJson) => true;

    public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        FlushCount++;
        Calls.Add("persistence");
        _order?.Add("persistence");
        if (ThrowOnFlush)
        {
            FailedCount++;
            throw new InvalidOperationException("The persistence flush failed.");
        }

        if (!FlushResult)
        {
            FailedCount++;
        }

        return Task.FromResult(FlushResult);
    }
}

internal sealed class FakeContentAgent : Content.IContentAgent
{
    public bool IsReady { get; private set; }

    public ContentRevision LiveRevision => ContentRevision.Empty;

    public List<string> Calls { get; } = [];

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("start");
        IsReady = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("stop");
        IsReady = false;
        return Task.CompletedTask;
    }
}

internal sealed class RecordingContentAgent : Content.IContentAgent
{
    private readonly List<string> _order;

    public RecordingContentAgent(List<string> order) => _order = order;

    public bool IsReady { get; private set; }

    public ContentRevision LiveRevision => ContentRevision.Empty;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        _order.Add("content-start");
        IsReady = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        _order.Add("content-stop");
        IsReady = false;
        return Task.CompletedTask;
    }
}

internal sealed class RecordingTickHost : CryBits.Server.Ticking.IServerTickHost
{
    private readonly List<string> _order;

    public RecordingTickHost(List<string> order) => _order = order;

    public bool IsRunning { get; private set; }

    public CryBits.Core.Time.Tick LastTick => CryBits.Core.Time.Tick.Zero;

    public long FaultedTickCount { get; set; }

    public int ObserverCount { get; set; }

    public bool Released { get; private set; }

    public int FlushCount { get; private set; }

    public bool FlushResult { get; init; } = true;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        IsRunning = true;
        _order.Add("tick-start");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        IsRunning = false;
        _order.Add("tick-stop");
        return Task.CompletedTask;
    }

    public ValueTask ReleaseSessionsAsync(CancellationToken cancellationToken = default)
    {
        Released = true;
        _order.Add("tick-release");
        return ValueTask.CompletedTask;
    }

    public Task<bool> FlushPersistenceAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        FlushCount++;
        _order.Add("persistence");
        return Task.FromResult(FlushResult);
    }
}

internal sealed class RecordingCommandIngress : ISessionCommandIngress
{
    private readonly List<string> _order;

    public RecordingCommandIngress(List<string> order) => _order = order;

    public bool Completed { get; private set; }

    public int Capacity => 0;

    public int Count => 0;

    public IReadOnlyCollection<SessionId> QueuedSessions => [];

    public bool TryEnqueue(in SessionCommand command) => !Completed;

    public int Remove(SessionId sessionId) => 0;

    public bool TryDequeue(out SessionCommand command)
    {
        command = default;
        return false;
    }

    public bool TryDequeue(SessionId sessionId, out SessionCommand command)
    {
        command = default;
        return false;
    }

    public ValueTask<SessionCommand?> ReadAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<SessionCommand?>(null);

    public ValueTask<SessionCommand?> ReadAsync(SessionId sessionId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<SessionCommand?>(null);

    public void Complete()
    {
        Completed = true;
        _order.Add("ingress-complete");
    }
}

internal sealed class FakeAdminService : Admin.IAdminService
{
    public Task<CryBits.Core.Results.Result<Admin.AdminCommandResult>> ExecuteAsync(
        Admin.AdminCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            CryBits.Core.Results.Result<Admin.AdminCommandResult>.Ok(
                new Admin.AdminCommandResult("ok", new Dictionary<string, string>())));
}

internal static class TestActorFactory
{
    public static SessionActor Create(
        FakeServerClock? clock = null,
        RecordingTransport? transport = null,
        ISessionDrainSteps? drain = null,
        FakeEntryGate? gate = null,
        RecordingCommandSink? commands = null,
        int capacity = 8,
        int authenticatingTimeout = 10_000,
        int activeIdleTimeout = 120_000)
    {
        return new SessionActor(
            new SessionId(Guid.CreateVersion7()),
            clock ?? new FakeServerClock(),
            new SessionFrames(transport ?? new RecordingTransport()),
            drain ?? new RecordingDrainSteps(),
            commands ?? new RecordingCommandSink(),
            gate ?? new FakeEntryGate { Baselines = { ZoneA } },
            new CryBits.Server.Options.SessionTimeoutOptions
            {
                AuthenticatingMilliseconds = authenticatingTimeout,
                ActiveIdleMilliseconds = activeIdleTimeout,
            },
            capacity);
    }

    public static readonly Guid ZoneA = Guid.Parse("11111111-1111-1111-1111-111111111111");
}
