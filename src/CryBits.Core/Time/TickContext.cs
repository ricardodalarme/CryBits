using CryBits.Core.Ids;

namespace CryBits.Core.Time;

/// <summary>
/// The immutable timing context of one simulation tick.
/// </summary>
/// <remarks>
/// Systems must read time and content identity from this value rather than from ambient state, so
/// that a tick can be replayed deterministically. A <see langword="default"/> instance is invalid:
/// its rate is uninitialized and its content revision is empty. Use <see cref="Create"/> at the
/// boundary that starts a tick loop.
/// </remarks>
/// <param name="Tick">The tick being simulated.</param>
/// <param name="Rate">The simulation frequency.</param>
/// <param name="ContentRevision">The content catalog revision the tick runs against.</param>
/// <param name="WorldSeed">The seed used for deterministic per-world randomness.</param>
public readonly record struct TickContext(
    Tick Tick,
    TickRate Rate,
    ContentRevision ContentRevision,
    ulong WorldSeed)
{
    /// <summary>How many ticks the world had run when this server's ticks started.</summary>
    public ulong ClockOffset { get; init; }

    /// <summary>Ticks the world has run; the time of day follows from it.</summary>
    public ulong WorldTick => (ulong)Tick.Value + ClockOffset;

    /// <summary>
    /// Gets a value indicating whether this context carries an initialized rate and a non-empty
    /// content revision.
    /// </summary>
    public bool IsValid => Rate.Hertz >= TickRate.MinHertz && !ContentRevision.IsEmpty;

    /// <summary>Creates a tick context after validating its required components.</summary>
    /// <param name="tick">The tick being simulated.</param>
    /// <param name="rate">The simulation frequency. Must be initialized.</param>
    /// <param name="revision">The content catalog revision. Must not be empty.</param>
    /// <param name="worldSeed">The seed used for deterministic per-world randomness.</param>
    /// <returns>A valid tick context.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="rate"/> is a <see langword="default"/> instance or
    /// <paramref name="revision"/> is empty.
    /// </exception>
    /// <remarks>
    /// The positional constructor remains available for deserialization and tests; this factory is
    /// the checked entry point used when a tick loop starts.
    /// </remarks>
    public static TickContext Create(Tick tick, TickRate rate, ContentRevision revision, ulong worldSeed)
    {
        var context = new TickContext(tick, rate, revision, worldSeed);
        context.ThrowIfInvalid();
        return context;
    }

    /// <summary>Throws when this context cannot drive a deterministic tick.</summary>
    /// <exception cref="InvalidOperationException">The rate is uninitialized or the revision is empty.</exception>
    public void ThrowIfInvalid()
    {
        if (Rate.Hertz < TickRate.MinHertz)
        {
            throw new InvalidOperationException(
                "The tick rate is not initialized; pass a constructed TickRate to TickContext.Create.");
        }

        if (ContentRevision.IsEmpty)
        {
            throw new InvalidOperationException("The content revision must not be empty.");
        }
    }
}
