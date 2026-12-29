using System.Buffers;
using CryBits.Client.Connection;
using CryBits.Client.Startup;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;

namespace CryBits.Client.Session;

/// <summary>
/// Receives frames on the network task, keeps them for the client loop and applies snapshots to the replica.
/// </summary>
public sealed class ClientReplication : IDisposable
{
    private readonly ClientLink _link;
    private readonly ClientSession _session;
    private readonly ClientRuntime _runtime;
    private readonly ClientFrameDecoder _decoder;
    private readonly MoveInputHistory _moves;
    private readonly SnapshotCodecOptions _codecOptions;
    private readonly Queue<ClientInboundFrame> _inbound = new();
    private readonly SemaphoreSlim _receiveGate = new(1, 1);
    private Task? _receiveLoop;
    private ClientInboundFrame? _pendingSnapshot;

    internal ClientReplication(
        ClientLink link,
        ClientSession session,
        ClientRuntime runtime,
        ClientFrameDecoder decoder,
        MoveInputHistory moves,
        GameModel game
    )
    {
        _link = link;
        _session = session;
        _runtime = runtime;
        _decoder = decoder;
        _moves = moves;
        _codecOptions = SnapshotCodecOptions.For(game);
    }

    /// <summary>The zone the server placed the player in, or empty.</summary>
    public Guid Zone { get; private set; }

    /// <summary>The number of snapshots applied.</summary>
    public long SnapshotCount { get; private set; }

    /// <summary>The number of older snapshots replaced by a newer one before a pump.</summary>
    public long CoalescedSnapshots { get; private set; }

    /// <summary>Returns whether a newer snapshot is waiting for the next pump.</summary>
    public bool HasPendingSnapshot => _pendingSnapshot is not null;

    internal void Start()
    {
        if (_receiveLoop is not null)
        {
            return;
        }

        var token = _link.EnsureLifetime().Token;
        _receiveLoop = Task.Run(() => ReceiveLoopAsync(token));
    }

    private async Task ReceiveLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && _link.Connection is not null)
            {
                ClientReceiveResult received;
                try
                {
                    received = await _link.Connection.ReceiveAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception)
                {
                    _session.Fire(ClientSessionEvent.ConnectionLost, _link.Now);
                    return;
                }

                if (!received.Success)
                {
                    // The transport closed. The host observes the session state on its next pump and can
                    // offer a reconnect; the loop never throws across a thread boundary.
                    _session.Fire(ClientSessionEvent.ConnectionLost, _link.Now);
                    return;
                }

                await _receiveGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    lock (_inbound)
                    {
                        if (received.Frame.TransportChannel == ChannelKind.Snapshots)
                        {
                            // Snapshots are state: the newest one supersedes every older one, so a slow
                            // frame coalesces instead of dropping the newest snapshot.
                            if (_pendingSnapshot is not null)
                            {
                                CoalescedSnapshots++;
                            }

                            _pendingSnapshot = received.Frame;
                            continue;
                        }

                        // A slow UI frame must not grow control traffic without bound. Control facts are
                        // ordered and normally small, so the oldest is dropped rather than the newest.
                        if (_inbound.Count >= 256)
                        {
                            _inbound.Dequeue();
                            _decoder.Fail();
                        }

                        _inbound.Enqueue(received.Frame);
                    }
                }
                finally
                {
                    _receiveGate.Release();
                }
            }
        }
        finally
        {
            _receiveLoop = null;
        }
    }

    internal async Task StopAsync()
    {
        var lifetime = _link.TakeLifetime();

        if (lifetime is not null)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
        }

        if (_receiveLoop is not null)
        {
            try
            {
                await _receiveLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The loop ends by cancellation.
            }

            _receiveLoop = null;
        }

        lifetime?.Dispose();
    }

    internal void ApplySnapshot(ReadOnlyMemory<byte> payload, bool keyframeResponse = false)
    {
        if (!_session.CanApplySnapshots)
        {
            return;
        }

        if (_link.Handshake is { State: ClientHandshakeState.AwaitingZoneReady })
        {
            var completed = _link.Handshake.AcceptZoneData(_link.Now);
            if (completed.Action == HandshakeAction.Reject)
            {
                _decoder.Fail();
                return;
            }
        }

        var decoded = SnapshotCodec.Read(new ReadOnlySequence<byte>(payload), _codecOptions);
        if (!decoded.Success)
        {
            _decoder.Fail();
            return;
        }

        // A snapshot-channel keyframe announces a warp, and so does a reliable keyframe response whose
        // header is a keyframe of another zone: all keyframes travel on the reliable ordered bulk stream,
        // so a stale response for a previous zone is always ordered before the warp keyframe and can
        // never switch the client back. A delta or a same-zone response keeps the strict response path.
        var previousZone = Zone;
        var keyframeAnnouncesZone =
            decoded.Header.Zone != new ZoneId(Zone) && (decoded.Header.Flags & SnapshotFlags.Keyframe) != 0;
        var result =
            keyframeResponse && !keyframeAnnouncesZone
                ? _runtime.ApplyKeyframeResponse(decoded)
                : _runtime.ApplySnapshot(decoded);
        Zone = _runtime.Synchronizer.Zone.Value;
        SnapshotCount++;

        if (Zone != previousZone)
        {
            _moves.Clear();
        }
        else
        {
            _moves.Acknowledge(result.AckInputSequence);
        }

        if (result.RequiresKeyframe)
        {
            RequestKeyframe();
        }
        else if (result.Applied)
        {
            AcknowledgeSnapshot(decoded.Header.Zone, result.SnapshotSequence);
        }
    }

    private void AcknowledgeSnapshot(ZoneId zone, uint sequence)
    {
        if (_link.Connection is not null && _session.IsActive)
        {
            _ = SendAcknowledgementAsync(new SnapshotAck(zone.Value, sequence));
        }
    }

    private async Task SendAcknowledgementAsync(SnapshotAck acknowledgement)
    {
        try
        {
            await _link
                .SendAsync(MessageIds.SnapshotAck, acknowledgement, _link.EnsureLifetime().Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A lost acknowledgement costs nothing but bandwidth: the next one supersedes it.
        }
    }

    private void RequestKeyframe()
    {
        if (_link.Connection is null || !_session.IsActive)
        {
            return;
        }

        var request = _runtime.Synchronizer.CreateKeyframeRequest();
        var payload = new ArrayBufferWriter<byte>();
        if (
            !MessageRegistry.TryWrite(
                MessageIds.KeyframeRequest,
                new KeyframeRequest(request.Zone.Value, request.LastSnapshotSequence),
                payload
            )
        )
        {
            return;
        }

        _ = SendKeyframeRequestAsync(payload.WrittenMemory);
    }

    private async Task SendKeyframeRequestAsync(ReadOnlyMemory<byte> payload)
    {
        try
        {
            await _link
                .Connection!.SendControlAsync(MessageIds.KeyframeRequest, payload, _link.EnsureLifetime().Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _decoder.Fail();
        }
    }

    /// <summary>Takes the newest snapshot received since the last call.</summary>
    internal ClientInboundFrame? TakeSnapshot()
    {
        lock (_inbound)
        {
            var snapshot = _pendingSnapshot;
            _pendingSnapshot = null;
            return snapshot;
        }
    }

    internal bool TryDequeue(out ClientInboundFrame frame)
    {
        lock (_inbound)
        {
            return _inbound.TryDequeue(out frame);
        }
    }

    internal void EnterZone(Guid zone)
    {
        Zone = zone;
        _runtime.Synchronizer.SetZone(new ZoneId(zone));
    }

    internal void ForgetZone() => Zone = Guid.Empty;

    internal void DiscardQueued()
    {
        lock (_inbound)
        {
            _inbound.Clear();
            _pendingSnapshot = null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _receiveGate.Dispose();
}
