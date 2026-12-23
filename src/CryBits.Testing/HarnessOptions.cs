using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Testing.Invariants;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.GroundItems;
using System.Collections.Immutable;

namespace CryBits.Testing;

/// <summary>
/// The configuration of one headless harness world.
/// </summary>
/// <remarks>
/// <para>
/// Content is the fixture snapshot the world simulates against; it is pinned for every tick, exactly as a
/// real zone pins a published revision. <see cref="WorldSeed"/> seeds the zone random streams and every
/// deterministic identity the simulation derives, and <see cref="Rate"/> is the fixed tick frequency. The
/// harness never reads the wall clock: <see cref="StartTick"/> is the only notion of when a run begins.
/// </para>
/// <para>
/// The persistence ports default to the in-memory fakes of <c>CryBits.Testing.Fakes</c>, so an
/// isolated run needs no database, journal, or server composition. A host that wants to assert on the
/// durable side passes its own implementation.
/// </para>
/// <para>
/// <see cref="FailureHooks"/> exists so a test can inject a synthetic invariant failure at a chosen tick and
/// prove the per-tick check fails loudly. Production configurations leave it empty.
/// </para>
/// </remarks>
public sealed record HarnessOptions
{
    private readonly ulong _partyIdSeed = PartyRegistry.DefaultIdSeed;
    private readonly ulong _tradeIdSeed = TradeRegistry.DefaultIdSeed;

    /// <summary>Gets the fixture content snapshot the world simulates against.</summary>
    /// <remarks>The snapshot must carry a non-empty <see cref="ContentSnapshot.Revision"/>.</remarks>
    public required ContentSnapshot Content { get; init; }

    /// <summary>Gets the stable identity of the simulated zone.</summary>
    public required ZoneId Zone { get; init; }

    /// <summary>Gets the world seed every deterministic stream and derived identity comes from.</summary>
    public ulong WorldSeed { get; init; }

    /// <summary>Gets the fixed simulation frequency.</summary>
    public TickRate Rate { get; init; } = new(30);

    /// <summary>Gets the first tick the run simulates.</summary>
    public Tick StartTick { get; init; } = Tick.Zero;

    /// <summary>Gets the lifetime of a ground stack in ticks, or zero when stacks never expire.</summary>
    public int GroundItemDespawnTicks { get; init; } = GroundItemSystem.DefaultDespawnTicks;

    /// <summary>Gets the party durability port, or <see langword="null"/> for the in-memory fake.</summary>
    public IPartyStore? PartyStore { get; init; }

    /// <summary>Gets the trade journal port, or <see langword="null"/> for the in-memory fake.</summary>
    public ITradeJournal? TradeJournal { get; init; }

    /// <summary>Gets the character snapshot sink, or <see langword="null"/> for the recording fake.</summary>
    public ICharacterSnapshotSink? SnapshotSink { get; init; }

    /// <summary>Gets the character snapshot extraction options.</summary>
    public CharacterSnapshotOptions SnapshotOptions { get; init; } = CharacterSnapshotOptions.Default;

    /// <summary>Gets the first party identity value, which a replay must reproduce.</summary>
    /// <remarks>
    /// Zero is normalized to <see cref="PartyRegistry.DefaultIdSeed"/> when the option is set, because that is
    /// the value the registry would use anyway. The two spellings therefore describe one run, and a record can
    /// never claim a seed the simulation did not use.
    /// </remarks>
    public ulong PartyIdSeed
    {
        get => _partyIdSeed;
        init => _partyIdSeed = value == 0 ? PartyRegistry.DefaultIdSeed : value;
    }

    /// <summary>Gets the first trade identity value, which a replay must reproduce.</summary>
    /// <remarks>Zero is normalized to <see cref="TradeRegistry.DefaultIdSeed"/> for the same reason as the party seed.</remarks>
    public ulong TradeIdSeed
    {
        get => _tradeIdSeed;
        init => _tradeIdSeed = value == 0 ? TradeRegistry.DefaultIdSeed : value;
    }

    /// <summary>
    /// Gets a value indicating whether a per-tick invariant violation throws
    /// <see cref="HarnessInvariantException"/> instead of being reported only.
    /// </summary>
    public bool ThrowOnInvariantViolation { get; init; } = true;

    /// <summary>Gets the synthetic invariant failure hooks of the run.</summary>
    public ImmutableArray<IInvariantFailureHook> FailureHooks { get; init; } =
        ImmutableArray<IInvariantFailureHook>.Empty;

    /// <summary>Gets the replication journal capacity in frames.</summary>
    public int JournalCapacity { get; init; } = 64;

    /// <summary>
    /// Gets the frozen game model to simulate, or <see langword="null"/> to use the default
    /// <c>RpgShared</c> + <c>RpgServer</c> model.
    /// </summary>
    public GameModel? Model { get; init; }
}
