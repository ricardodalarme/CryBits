using CryBits.Core.Ids;

namespace CryBits.Core.Time;

/// <summary>
/// The immutable timing context of one simulation tick.
/// </summary>
/// <remarks>
/// Systems must read time and content identity from this value rather than from ambient state, so
/// that a tick can be replayed deterministically.
/// </remarks>
/// <param name="Tick">The tick being simulated.</param>
/// <param name="Rate">The simulation frequency.</param>
/// <param name="ContentRevision">The content catalog revision the tick runs against.</param>
/// <param name="WorldSeed">The seed used for deterministic per-world randomness.</param>
public readonly record struct TickContext(
    Tick Tick,
    TickRate Rate,
    ContentRevision ContentRevision,
    ulong WorldSeed);
