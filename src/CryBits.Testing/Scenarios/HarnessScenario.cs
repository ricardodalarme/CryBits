using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Trade;

namespace CryBits.Testing.Scenarios;

/// <summary>
/// An immutable, replayable simulation scenario: content, configuration, and the actions applied per tick.
/// </summary>
/// <remarks>
/// <para>
/// A scenario is the unit a replay record captures. It pins the fixture content snapshot, the zone, the start
/// tick, the tick rate, the world seed, the tick count, the ground-item lifetime, the party and trade identity
/// seeds, and the ordered actions the run applies. Building the world from the scenario is the only supported
/// entry point, so the record and the run cannot disagree about configuration.
/// </para>
/// <para>
/// The scenario runs the real <c>CryBits.Simulation</c> systems and the real movement kernel; nothing is
/// mocked. Time is the <see cref="HarnessClock"/>, content is the fixture snapshot, and the persistence ports
/// default to the in-memory fakes.
/// </para>
/// </remarks>
public sealed class HarnessScenario
{
    /// <summary>Initializes a scenario.</summary>
    /// <param name="content">The fixture content snapshot.</param>
    /// <param name="worldSeed">The world seed of the run.</param>
    /// <param name="zone">The simulated zone.</param>
    /// <param name="map">The default map of scenario spawns.</param>
    /// <param name="rate">The fixed tick rate.</param>
    /// <param name="startTick">The first simulated tick.</param>
    /// <param name="tickCount">The number of ticks a full run simulates.</param>
    /// <param name="groundItemDespawnTicks">The ground-stack lifetime, or zero for no expiry.</param>
    /// <param name="partyIdSeed">The first party identity value of the run.</param>
    /// <param name="tradeIdSeed">The first trade identity value of the run.</param>
    /// <param name="actions">The scheduled actions, sorted by tick.</param>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> or <paramref name="actions"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An action precedes the start tick.</exception>
    internal HarnessScenario(
        ContentSnapshot content,
        ulong worldSeed,
        ZoneId zone,
        MapId map,
        TickRate rate,
        Tick startTick,
        int tickCount,
        int groundItemDespawnTicks,
        ulong partyIdSeed,
        ulong tradeIdSeed,
        ImmutableArray<ScenarioAction> actions
    )
    {
        ArgumentNullException.ThrowIfNull(content);

        if (actions.IsDefault)
        {
            throw new ArgumentException("The action array must be initialized.", nameof(actions));
        }

        Content = content;
        WorldSeed = worldSeed;
        Zone = zone;
        Map = map;
        Rate = rate;
        StartTick = startTick;
        TickCount = tickCount;
        GroundItemDespawnTicks = groundItemDespawnTicks;
        PartyIdSeed = partyIdSeed == 0 ? PartyRegistry.DefaultIdSeed : partyIdSeed;
        TradeIdSeed = tradeIdSeed == 0 ? TradeRegistry.DefaultIdSeed : tradeIdSeed;
        Actions = actions;

        var log = ImmutableArray.CreateBuilder<string>(actions.Length);
        for (var index = 0; index < actions.Length; index++)
        {
            var action = actions[index];
            if (action.Tick.Value < startTick.Value)
            {
                throw new ArgumentException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The action '{action.Describe()}' is scheduled at tick {action.Tick.Value}, before the scenario starts at {startTick.Value}."
                    ),
                    nameof(actions)
                );
            }

            log.Add(string.Create(CultureInfo.InvariantCulture, $"t{action.Tick.Value}:{action.Describe()}"));
        }

        CommandLog = log.MoveToImmutable();
    }

    /// <summary>Gets the fixture content snapshot the scenario simulates against.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>Gets the world seed of the run.</summary>
    public ulong WorldSeed { get; }

    /// <summary>Gets the simulated zone.</summary>
    public ZoneId Zone { get; }

    /// <summary>Gets the default map of scenario spawns.</summary>
    public MapId Map { get; }

    /// <summary>Gets the fixed tick rate.</summary>
    public TickRate Rate { get; }

    /// <summary>Gets the first simulated tick.</summary>
    public Tick StartTick { get; }

    /// <summary>Gets the number of ticks a full run simulates.</summary>
    public int TickCount { get; }

    /// <summary>Gets the ground-stack lifetime in ticks, or zero when stacks never expire.</summary>
    public int GroundItemDespawnTicks { get; }

    /// <summary>Gets the first party identity value of the run.</summary>
    /// <remarks>
    /// A party record changes the state hash through its identity, so a replay must reproduce the seed. Zero is
    /// normalized to <see cref="PartyRegistry.DefaultIdSeed"/> here and in the options, so the recorded seed is
    /// always the seed the registries actually use.
    /// </remarks>
    public ulong PartyIdSeed { get; }

    /// <summary>Gets the first trade identity value of the run.</summary>
    /// <remarks>
    /// A trade record changes the state hash through its identity, so a replay must reproduce the seed. Zero is
    /// normalized to <see cref="TradeRegistry.DefaultIdSeed"/> here and in the options.
    /// </remarks>
    public ulong TradeIdSeed { get; }

    /// <summary>Gets the scheduled actions, sorted by tick and then by declaration order.</summary>
    public ImmutableArray<ScenarioAction> Actions { get; }

    /// <summary>Gets the canonical action log of the scenario, one line per scheduled action.</summary>
    /// <remarks>The log is what a replay record stores, so a structural scenario change is visible without a run.</remarks>
    public ImmutableArray<string> CommandLog { get; }

    /// <summary>Creates the harness options of a full run of this scenario.</summary>
    /// <returns>Options that pin the scenario configuration and use the in-memory ports.</returns>
    public HarnessOptions ToOptions() =>
        new()
        {
            Content = Content,
            Zone = Zone,
            WorldSeed = WorldSeed,
            Rate = Rate,
            StartTick = StartTick,
            GroundItemDespawnTicks = GroundItemDespawnTicks,
            PartyIdSeed = PartyIdSeed,
            TradeIdSeed = TradeIdSeed,
        };

    /// <summary>Creates a harness world scheduled with this scenario's actions.</summary>
    /// <param name="options">
    /// Options that override the harness-only settings such as failure injection, or <see langword="null"/>
    /// for <see cref="ToOptions"/>.
    /// </param>
    /// <returns>The scheduled world.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="options"/> changes the content instance, zone, seed, rate, start tick, ground-item
    /// lifetime, or identity seed of the scenario.
    /// </exception>
    public HarnessWorld CreateWorld(HarnessOptions? options = null)
    {
        var resolved = options ?? ToOptions();
        Validate(resolved);

        var world = new HarnessWorld(resolved);
        world.Schedule(this);
        return world;
    }

    /// <summary>Runs the whole scenario.</summary>
    /// <param name="options">
    /// Options that override the harness-only settings, or <see langword="null"/> for the scenario defaults.
    /// </param>
    /// <returns>The per-tick results of the run.</returns>
    public HarnessRunResult Run(HarnessOptions? options = null) => CreateWorld(options).Run(TickCount);

    /// <summary>Rejects options that would change what the scenario means.</summary>
    private void Validate(HarnessOptions options)
    {
        if (!ReferenceEquals(options.Content, Content))
        {
            throw new ArgumentException(
                "The harness options must use the same content snapshot instance the scenario was built with; a replay cannot compare two catalog instances.",
                nameof(options)
            );
        }

        if (!options.Zone.Equals(Zone))
        {
            throw new ArgumentException(
                $"The harness options simulate zone {options.Zone} but the scenario is zone {Zone}.",
                nameof(options)
            );
        }

        if (options.WorldSeed != WorldSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The harness options use seed {options.WorldSeed} but the scenario uses {WorldSeed}."
                ),
                nameof(options)
            );
        }

        if (options.Rate.Hertz != Rate.Hertz)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The harness options use {options.Rate.Hertz} Hz but the scenario uses {Rate.Hertz} Hz."
                ),
                nameof(options)
            );
        }

        if (options.StartTick != StartTick)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The harness options start at tick {options.StartTick.Value} but the scenario starts at {StartTick.Value}."
                ),
                nameof(options)
            );
        }

        if (options.GroundItemDespawnTicks != GroundItemDespawnTicks)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The harness options expire ground stacks after {options.GroundItemDespawnTicks} tick(s) but the scenario uses {GroundItemDespawnTicks}."
                ),
                nameof(options)
            );
        }

        if (options.PartyIdSeed != PartyIdSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The harness options seed party identities at {options.PartyIdSeed} but the scenario uses {PartyIdSeed}."
                ),
                nameof(options)
            );
        }

        if (options.TradeIdSeed != TradeIdSeed)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The harness options seed trade identities at {options.TradeIdSeed} but the scenario uses {TradeIdSeed}."
                ),
                nameof(options)
            );
        }
    }
}
