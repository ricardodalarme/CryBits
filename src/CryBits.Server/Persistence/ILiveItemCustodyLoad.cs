using CryBits.Persistence.Models;

namespace CryBits.Server.Persistence;

/// <summary>
/// Adjusts a loaded character record for ground stacks that are still live in the world.
/// </summary>
/// <remarks>
/// While a dropped stack is held as custody of its owner, a durable save writes the stack back into the
/// owner's record so a stop before pickup conserves it. Loading that same record while the ground stack is
/// still live would therefore show the stack twice: once in the inventory and once on the ground. The load
/// path calls <see cref="ExcludeLiveEscrow"/> once, before building the spawn request and its components, so
/// the simulated inventory and the snapshot the session drains with both agree with the live world.
/// </remarks>
public interface ILiveItemCustodyLoad
{
    /// <summary>Removes the stacks currently held in live ground custody from a loaded record.</summary>
    /// <param name="record">The durable record loaded for the session.</param>
    /// <returns>The record without the stacks that are live on the ground, or the same record when none are.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The adjustment is applied once per load. Callers must use the returned record for both the spawn
    /// components and the session snapshot; binding a record again must not subtract the same live escrow
    /// a second time.
    /// </remarks>
    CharacterRecord ExcludeLiveEscrow(CharacterRecord record);
}
