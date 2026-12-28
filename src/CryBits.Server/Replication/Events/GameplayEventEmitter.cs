using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Sessions;

namespace CryBits.Server.Replication.Events;

/// <summary>Frames the server's reliable messages for one observer.</summary>
/// <remarks>
/// <see cref="SessionFrames"/> owns the per-channel sequence counter; this type writes no frame header itself.
/// </remarks>
public sealed class GameplayEventEmitter
{
    private readonly ISessionFrames _frames;

    /// <summary>Creates the emitter for one observer.</summary>
    /// <param name="frames">The session seam that frames the payload and owns the sequences.</param>
    /// <exception cref="ArgumentNullException"><paramref name="frames"/> is <see langword="null"/>.</exception>
    public GameplayEventEmitter(ISessionFrames frames)
    {
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
    }

    /// <summary>Emits one module event envelope for this observer.</summary>
    /// <param name="message">The module event payload.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitModuleAsync(ModuleEvent message, CancellationToken cancellationToken = default) =>
        EmitMessageAsync(MessageIds.ModuleEvent, message, cancellationToken);

    /// <summary>Emits the marks of this observer's map.</summary>
    /// <param name="message">Marks already chosen for this observer.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the message was framed.</returns>
    public ValueTask<bool> EmitMapMarksAsync(MapMarks message, CancellationToken cancellationToken = default) =>
        EmitMessageAsync(MessageIds.MapMarks, message, cancellationToken);

    /// <summary>Emits what this observer has explored of its map.</summary>
    /// <param name="message">Chunks of the observer's own character.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the message was framed.</returns>
    public ValueTask<bool> EmitMapExploredAsync(MapExplored message, CancellationToken cancellationToken = default) =>
        EmitMessageAsync(MessageIds.MapExplored, message, cancellationToken);

    private async ValueTask<bool> EmitMessageAsync(
        ushort messageId,
        object message,
        CancellationToken cancellationToken
    )
    {
        var payload = new System.Buffers.ArrayBufferWriter<byte>(64);
        try
        {
            if (
                !MessageRegistry.TryWrite(messageId, message, payload)
                || payload.WrittenCount > FrameCodec.GetMaxPayloadLength(MessageChannel.Control)
            )
            {
                SkippedEventCount++;
                return false;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            SkippedEventCount++;
            return false;
        }

        await _frames
            .SendAsync(messageId, MessageChannel.Control, payload.WrittenMemory, cancellationToken)
            .ConfigureAwait(false);

        EmittedEventCount++;
        return true;
    }

    /// <summary>The number of events skipped because the observer cannot resolve their subject.</summary>
    public int SkippedEventCount { get; private set; }

    /// <summary>The number of events framed.</summary>
    public int EmittedEventCount { get; private set; }
}
