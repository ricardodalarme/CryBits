using CryBits.Core.Results;
using CryBits.Server.Saving;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// Queues a character snapshot during a drain.
/// </summary>
/// <remarks>
/// The seam keeps the session actor free of persistence types. The composition root adapts it to the
/// debounced character persistence worker. It enqueues only; durability is the worker's shutdown flush.
/// </remarks>
public interface ICharacterSessionPersistence
{
    /// <summary>Queues one character snapshot.</summary>
    /// <param name="snapshot">The runtime snapshot captured by the session.</param>
    /// <param name="cancellationToken">Cancels the enqueue.</param>
    /// <returns>Success when the snapshot was queued, or a persistence failure.</returns>
    ValueTask<Result> EnqueueAsync(SessionCharacter snapshot, CancellationToken cancellationToken = default);
}
