using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Server.Content;
using CryBits.Server.World;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Tests.LiveContent;

/// <summary>The shared doubles and fixture values of the content-agent tests.</summary>
internal static class ContentAgentTestKit
{
    /// <summary>The first content revision used by the tests.</summary>
    internal static readonly ContentRevision RevisionA =
        new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));

    /// <summary>The second content revision used by the tests.</summary>
    internal static readonly ContentRevision RevisionB =
        new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));

    /// <summary>Creates deterministic bundle bytes and their digest.</summary>
    /// <param name="seed">The first byte, which makes bundles distinct.</param>
    /// <returns>The bytes and the digest the live descriptor must carry.</returns>
    internal static (byte[] Bytes, ContentHash Hash) Bundle(byte seed)
    {
        var bytes = new byte[32];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)((seed + i) & 0xFF);
        }

        return (bytes, ContentHash.From(bytes));
    }

    /// <summary>Makes a source report a live revision whose bundle bytes hash to its descriptor.</summary>
    /// <param name="source">The source to configure.</param>
    /// <param name="revision">The revision to report live.</param>
    /// <param name="seed">The bundle seed, which makes two activations distinct.</param>
    /// <returns>The descriptor now reported as live.</returns>
    internal static LiveContentDescriptor Install(
        FakeLiveContentSource source,
        ContentRevision revision,
        byte seed = 1)
    {
        var (bytes, hash) = Bundle(seed);
        source.SetLive(new LiveContentDescriptor(revision, hash), bytes);
        return new LiveContentDescriptor(revision, hash);
    }

    /// <summary>Creates a snapshot carrying a revision but no catalogs.</summary>
    /// <param name="revision">The revision to report.</param>
    /// <returns>The snapshot, which content validation accepts.</returns>
    internal static ContentSnapshot Snapshot(ContentRevision revision) =>
        ContentSnapshot.Empty.WithRevision(revision);

    /// <summary>Creates an agent wired to deterministic doubles.</summary>
    /// <param name="readiness">The readiness state the agent publishes into.</param>
    /// <param name="source">The fake content-service port.</param>
    /// <param name="decoder">The fake decoder.</param>
    /// <param name="metrics">The optional metrics sink.</param>
    /// <param name="configure">An optional options override.</param>
    /// <returns>The agent to exercise.</returns>
    internal static ContentAgent Create(
        out ContentReadinessState readiness,
        out FakeLiveContentSource source,
        out FakeBundleDecoder decoder,
        ContentAgentMetrics? metrics = null,
        Action<ContentAgentOptions>? configure = null)
    {
        readiness = new ContentReadinessState();
        source = new FakeLiveContentSource();
        decoder = new FakeBundleDecoder();

        var options = new ContentAgentOptions
        {
            Endpoint = "http://localhost:5180",
            Token = "test-token",
            PollIntervalMilliseconds = 25,
            InitialBackoffMilliseconds = 1,
            MaxBackoffMilliseconds = 5,
            WatchRetryMilliseconds = 5,
            StartupBudgetMilliseconds = 2000,
        };
        configure?.Invoke(options);

        return new ContentAgent(
            readiness,
            source,
            decoder,
            options,
            NullLogger<ContentAgent>.Instance,
            metrics);
    }

    /// <summary>Waits for a condition without making the test depend on a fixed sleep.</summary>
    /// <param name="condition">The condition to poll.</param>
    /// <param name="timeoutMilliseconds">The timeout.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    /// <exception cref="TimeoutException">The condition did not hold in time.</exception>
    internal static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 10000)
    {
        var deadline = Environment.TickCount64 + timeoutMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        throw new TimeoutException("The expected content-agent state was not reached in time.");
    }
}

/// <summary>
/// A fake content-service port that records the threads it is called on and lets a test push watch
/// events.
/// </summary>
/// <remarks>
/// The live descriptor, its bundle bytes, and the failure switches are guarded by one lock so a test can
/// reconfigure the source while the agent is polling.
/// </remarks>
internal sealed class FakeLiveContentSource : ILiveContentSource
{
    private readonly Channel<LiveContentChange> _changes = Channel.CreateUnbounded<LiveContentChange>();
    private readonly ConcurrentQueue<int> _threadIds = new();
    private readonly Lock _gate = new();
    private LiveContentDescriptor _live = LiveContentDescriptor.Empty;
    private byte[] _bundle = [];
    private Exception? _getLiveFailure;
    private Func<LiveContentDescriptor, Task<ReadOnlyMemory<byte>>>? _downloadHandler;
    private Func<CancellationToken, Task<LiveContentDescriptor>>? _getLiveHandler;
    private int _getLiveCalls;
    private int _downloadCalls;
    private int _watchStarts;
    private int _watchStops;
    private bool _watchCompleted;

    /// <summary>Sets the descriptor <see cref="GetLiveAsync"/> reports and the bytes it serves.</summary>
    /// <param name="descriptor">The live descriptor.</param>
    /// <param name="bundle">The bundle bytes the default download returns.</param>
    internal void SetLive(LiveContentDescriptor descriptor, byte[] bundle)
    {
        lock (_gate)
        {
            _live = descriptor;
            _bundle = bundle;
        }
    }

    /// <summary>Sets only the live descriptor, leaving the served bundle unchanged.</summary>
    /// <param name="descriptor">The live descriptor.</param>
    internal void SetLive(LiveContentDescriptor descriptor)
    {
        lock (_gate)
        {
            _live = descriptor;
        }
    }

    /// <summary>Sets the bytes the default download returns.</summary>
    /// <param name="bundle">The bundle bytes.</param>
    internal void SetBundle(byte[] bundle)
    {
        lock (_gate)
        {
            _bundle = bundle;
        }
    }

    /// <summary>The descriptor <see cref="GetLiveAsync"/> reports.</summary>
    internal LiveContentDescriptor Live
    {
        get
        {
            lock (_gate)
            {
                return _live;
            }
        }
    }

    /// <summary>The bytes the default download returns.</summary>
    internal byte[] Bundle
    {
        get
        {
            lock (_gate)
            {
                return _bundle;
            }
        }
    }

    /// <summary>An optional download override; the default returns the installed bundle.</summary>
    internal Func<LiveContentDescriptor, Task<ReadOnlyMemory<byte>>>? DownloadHandler
    {
        get
        {
            lock (_gate)
            {
                return _downloadHandler;
            }
        }

        set
        {
            lock (_gate)
            {
                _downloadHandler = value;
            }
        }
    }

    /// <summary>An optional live-read override; the default reports <see cref="Live"/>.</summary>
    internal Func<CancellationToken, Task<LiveContentDescriptor>>? GetLiveHandler
    {
        get
        {
            lock (_gate)
            {
                return _getLiveHandler;
            }
        }

        set
        {
            lock (_gate)
            {
                _getLiveHandler = value;
            }
        }
    }

    /// <summary>A failure thrown by <see cref="GetLiveAsync"/> when set.</summary>
    internal Exception? GetLiveFailure
    {
        get
        {
            lock (_gate)
            {
                return _getLiveFailure;
            }
        }

        set
        {
            lock (_gate)
            {
                _getLiveFailure = value;
            }
        }
    }

    /// <summary>The managed thread ids the source was called on.</summary>
    internal IReadOnlyCollection<int> ThreadIds => _threadIds;

    /// <summary>The number of live reads.</summary>
    internal int GetLiveCalls => Volatile.Read(ref _getLiveCalls);

    /// <summary>The number of bundle downloads.</summary>
    internal int DownloadCalls => Volatile.Read(ref _downloadCalls);

    /// <summary>The number of watch streams that ended.</summary>
    internal int WatchStarts => Volatile.Read(ref _watchStarts);

    internal int WatchStops => Volatile.Read(ref _watchStops);

    /// <inheritdoc />
    public Task<LiveContentDescriptor> GetLiveAsync(CancellationToken cancellationToken = default)
    {
        _threadIds.Enqueue(Environment.CurrentManagedThreadId);
        Interlocked.Increment(ref _watchStarts);
        Interlocked.Increment(ref _getLiveCalls);

        Func<CancellationToken, Task<LiveContentDescriptor>>? handler;
        Exception? failure;
        LiveContentDescriptor live;
        lock (_gate)
        {
            handler = _getLiveHandler;
            failure = _getLiveFailure;
            live = _live;
        }

        if (handler is not null)
        {
            return handler(cancellationToken);
        }

        return failure is not null
            ? Task.FromException<LiveContentDescriptor>(failure)
            : Task.FromResult(live);
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> DownloadBundleAsync(
        LiveContentDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        _threadIds.Enqueue(Environment.CurrentManagedThreadId);
        Interlocked.Increment(ref _downloadCalls);
        await Task.Yield();

        byte[] bundle;
        Func<LiveContentDescriptor, Task<ReadOnlyMemory<byte>>>? handler;
        lock (_gate)
        {
            bundle = _bundle;
            handler = _downloadHandler;
        }

        if (handler is not null)
        {
            return await handler(descriptor).ConfigureAwait(false);
        }

        return bundle;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<LiveContentChange> WatchAsync(
        ContentRevision afterRevision,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        _threadIds.Enqueue(Environment.CurrentManagedThreadId);

        try
        {
            await foreach (var change in _changes.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return change;
            }
        }
        finally
        {
            Interlocked.Increment(ref _watchStops);
        }
    }

    /// <summary>Queues one watch event.</summary>
    /// <param name="change">The event to deliver.</param>
    internal void Push(LiveContentChange change) => _changes.Writer.TryWrite(change);

    /// <summary>Completes the watch stream so the agent re-opens it.</summary>
    internal void CompleteWatch()
    {
        lock (_gate)
        {
            if (_watchCompleted)
            {
                return;
            }

            _watchCompleted = true;
        }

        _changes.Writer.TryComplete();
    }
}

/// <summary>A decoder stub that records its calls and can be scripted to fail.</summary>
internal sealed class FakeBundleDecoder : IContentBundleDecoder
{
    private int _calls;

    /// <summary>The decode behaviour; the default returns a snapshot with the expected revision.</summary>
    internal Func<ReadOnlyMemory<byte>, ContentHash, ContentRevision, ContentSnapshotDecodeResult>? Handler
    {
        get;
        set;
    }

    /// <summary>The number of decode calls.</summary>
    internal int Calls => Volatile.Read(ref _calls);

    /// <inheritdoc />
    public ContentSnapshotDecodeResult Decode(
        ReadOnlyMemory<byte> bundle,
        ContentHash expectedSchemaHash,
        ContentRevision expectedRevision)
    {
        Interlocked.Increment(ref _calls);
        var installed = Handler;
        return installed is null
            ? ContentSnapshotDecodeResult.Ok(ContentAgentTestKit.Snapshot(expectedRevision))
            : installed(bundle, expectedSchemaHash, expectedRevision);
    }
}
