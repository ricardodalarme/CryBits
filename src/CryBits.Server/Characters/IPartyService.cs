using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Server.Characters;

/// <summary>
/// Durable party membership as the character lifecycle needs it.
/// </summary>
/// <remarks>
/// Every member is asynchronous and runs off the simulation tick. A missing party is a successful
/// <see langword="null"/>, because "the character has no party" is normal, not a failure.
/// </remarks>
public interface IPartyService
{
    /// <summary>Restores the party a character belongs to.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The party, <see langword="null"/> when none, or a persistence failure.</returns>
    Task<Result<PartyRecord?>> GetPartyAsync(Guid characterId, CancellationToken cancellationToken = default);

    /// <summary>Removes a character from its party during a drain.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success when the character has no party or left it.</returns>
    Task<Result> LeaveAsync(Guid characterId, CancellationToken cancellationToken = default);
}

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
    ValueTask<Result> EnqueueAsync(CharacterSnapshot snapshot, CancellationToken cancellationToken = default);
}
