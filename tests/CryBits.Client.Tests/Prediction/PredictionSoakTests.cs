using System.Collections.Immutable;
using CryBits.Client.Commands;
using CryBits.Client.Prediction;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Determinism;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Movement;
using SimWorld = CryBits.Simulation.Ecs.World;
using VitalsComponent = CryBits.Contracts.Components.Vitals;
using CryBits.Simulation.Zones;

namespace CryBits.Client.Tests.Prediction;

/// <summary>
/// Walks the client prediction around obstacles over a bad link for ten simulated minutes.
/// </summary>
/// <remarks>
/// <para>
/// The server is the real <see cref="MovementSystem"/>, driven at 30 Hz in simulated time, so the soak
/// costs seconds in CI while covering the same 18,000 ticks a player would take ten minutes to walk.
/// The link models one-way 150 ms latency (rounded up to five 30 Hz ticks) and 5% datagram loss on both
/// reliable-ordered lanes, because loss on a reliable lane delays every later message until it is
/// retransmitted.
/// </para>
/// <para>
/// The client picks its heading from its own predicted position, like a player steering with the
/// keyboard, and reconciles every snapshot exactly as <c>ClientRuntime</c> does. Any nonzero reconcile
/// delta is a visible correction: it moves the drawn character away from where the prediction drew it.
/// </para>
/// </remarks>
public sealed class PredictionSoakTests
{
    private const int Hertz = 30;
    private const int TenMinutesInTicks = 10 * 60 * Hertz;
    private const int LatencyTicks = 5;
    private const int LossPermille = 50;
    private const ulong WorldSeed = 0x50AC_1234UL;
    private const ulong NetworkSeed = 0xF00D_CAFEUL;

    private static readonly ZoneId Zone = new(Guid.Parse("d1000000-0000-4000-8000-000000000001"));
    private static readonly MapId Map = new(Guid.Parse("d1000000-0000-4000-8000-000000000002"));
    private static readonly ContentRevision Revision = new(Guid.Parse("d1000000-0000-4000-8000-000000000003"));
    private static readonly ContentId<ClassDefinition> ClassId = new(Guid.Parse("d1000000-0000-4000-8000-000000000004"));
    private static readonly EntityKey PlayerKey = new(Guid.Parse("d1000000-0000-4000-8000-000000000005"));
    private static readonly TilePosition Start = new(4, 4);
    private static readonly TilePosition[] Corners =
    [
        new(27, 4),
        new(27, 27),
        new(4, 27),
        new(4, 4),
    ];

    [Fact]
    public void Walking_around_obstacles_for_ten_minutes_with_150ms_delay_and_5_percent_loss_needs_no_visible_correction()
    {
        ContentSnapshot content = BuildContent();
        var world = new SimWorld();
        RegisterComponents(world);
        var boundary = new BuffersPhaseBoundary(world);
        var spatial = new ZoneSpatialIndex();
        var journal = new ReplicationJournal(8);
        var random = new ZoneRandomStreams(WorldSeed, Zone);
        SystemGraph graph = SystemGraph.Build(
            world.Components,
            [SystemDescriptor.FromInstance(new MovementSystem())],
            boundary);

        EntityHandle player = world.Create(PlayerKey);
        MovementRules rules = content.Rules.Movement;
        WorldPosition startWorld = Start.ToWorldCenter();
        world.Add(player, new Position(Map, startWorld, Direction.Down));
        world.Add(player, new Movement(0, MovementMode.Run, rules.RunUnitsPerTick, Moving: false));
        world.Add(player, new VitalsComponent(100, 0, 100, 0));
        world.Add(player, new PlayerProfile(default, ClassId, 0));

        var collision = new MapCatalogCollision(content.Maps);
        var prediction = new PredictionQueue(
            new EntityHandle(1, 1),
            new Position(Map, startWorld, Direction.Down),
            new MapWalls(collision, Map),
            rules);

        var commands = new LossyOrderedChannel<MoveCommand>(NetworkSeed, LossPermille, LatencyTicks);
        var snapshots = new LossyOrderedChannel<ServerSnapshot>(NetworkSeed ^ 0xA5A5_5A5AUL, LossPermille, LatencyTicks);
        var dueCommands = new List<MoveCommand>();
        var dueSnapshots = new List<ServerSnapshot>();

        uint sequence = 0;
        int waypoint = 0;
        TilePosition nextTile = NextTile(collision, Start, Corners[waypoint]);
        TilePosition lastTile = Start;
        int corrections = 0;
        int visible = 0;
        long worstDeltaSquared = 0;
        long firstCorrectionTick = 0;
        int correctionStarted = 0;
        int unackedPeak = 0;
        int moves = 0;
        WorldPosition startCheck = startWorld;
        var lastProgressTick = 1L;

        for (var tick = 1; tick <= TenMinutesInTicks; tick++)
        {
            // One 30 Hz frame passes, advancing any smoothing before new server state arrives.
            prediction.AdvanceVisual(1000 / Hertz);

            // Deliver what the network carried to each end before this tick.
            dueSnapshots.Clear();
            snapshots.Deliver(tick, dueSnapshots);
            foreach (ServerSnapshot snapshot in dueSnapshots)
            {
                PredictionReconcileResult reconcile = prediction.Reconcile(snapshot.Position, snapshot.AckInputSequence);
                if (reconcile.DeltaUnits != 0)
                {
                    corrections++;
                    if (!reconcile.CorrectionStarted)
                    {
                        visible++;
                    }

                    worstDeltaSquared = Math.Max(worstDeltaSquared, reconcile.DeltaUnits);
                    if (firstCorrectionTick == 0)
                    {
                        firstCorrectionTick = tick;
                    }
                }

                if (reconcile.CorrectionStarted)
                {
                    correctionStarted++;
                }
            }

            // The player steers toward the next path tile using only what is drawn.
            WorldPosition here = prediction.Position.World;
            TilePosition tile = here.ToTile();
            if (tile != lastTile)
            {
                lastTile = tile;
                if (tile == Corners[waypoint])
                {
                    waypoint = (waypoint + 1) % Corners.Length;
                }

                nextTile = NextTile(collision, tile, Corners[waypoint]);
            }

            WorldPosition target = nextTile.ToWorldCenter();
            Heading heading = Heading.FromVector(target.X - here.X, target.Y - here.Y);

            // The client sends and predicts one input every tick, including standing still.
            sequence++;
            var pending = PendingCommand.Move(sequence, heading, MovementMode.Run);
            prediction.Predict(pending);
            commands.Send(tick, new MoveCommand(player, sequence, heading.Value, MovementMode.Run));
            unackedPeak = Math.Max(unackedPeak, prediction.Unacked.Count);

            // Server tick: the commands the reliable lane delivered apply through the real system.
            dueCommands.Clear();
            commands.Deliver(tick, dueCommands);
            foreach (MoveCommand command in dueCommands)
            {
                boundary.Commands.Add(command);
            }

            var context = new SystemContext(
                world,
                content,
                new TickContext(new Tick(tick), new TickRate(Hertz), Revision, WorldSeed),
                spatial,
                journal,
                random,
                boundary.Commands,
                boundary.Events,
                boundary.Structural);
            graph.ExecutePhase(SystemPhase.Simulation, in context);
            boundary.Commands.Clear();

            Position authoritative = world.Read<Position>(player);
            uint ack = world.Read<Movement>(player).Sequence;
            snapshots.Send(tick, new ServerSnapshot(authoritative, ack));

            if (authoritative.World != startCheck)
            {
                startCheck = authoritative.World;
                lastProgressTick = tick;
            }

            if (tick - lastProgressTick > Hertz * 20)
            {
                Assert.Fail($"The player stopped making progress at tick {tick-1} near tile {authoritative.Tile}.");
            }

            moves++;
        }

        Assert.True(moves >= TenMinutesInTicks);
        Assert.True(commands.Lost > 0, "The command lane must actually lose some datagrams.");
        Assert.True(snapshots.Lost > 0, "The snapshot lane must actually lose some datagrams.");
        Assert.True(visible == 0, string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Visible corrections: {visible} of {corrections} (first tick {firstCorrectionTick}, worst delta squared {worstDeltaSquared}, smoothed starts {correctionStarted}, unacked peak {unackedPeak}, cmd sent/lost {commands.Sent}/{commands.Lost}, snap sent/lost {snapshots.Sent}/{snapshots.Lost}, final predicted {prediction.Position.World}, server {world.Read<Position>(player).World}, ack {prediction.LastAckedSequence}/{world.Read<Movement>(player).Sequence})."));
    }

    [Fact]
    public void Redundant_fast_inputs_walk_for_three_minutes_with_5_percent_loss_and_no_visible_correction()
    {
        const int Ticks = 3 * 60 * Hertz;
        ContentSnapshot content = BuildContent();
        var world = new SimWorld();
        RegisterComponents(world);
        var boundary = new BuffersPhaseBoundary(world);
        var spatial = new ZoneSpatialIndex();
        var journal = new ReplicationJournal(8);
        var random = new ZoneRandomStreams(WorldSeed, Zone);
        SystemGraph graph = SystemGraph.Build(
            world.Components,
            [SystemDescriptor.FromInstance(new MovementSystem())],
            boundary);

        EntityHandle player = world.Create(PlayerKey);
        MovementRules rules = content.Rules.Movement;
        WorldPosition startWorld = Start.ToWorldCenter();
        world.Add(player, new Position(Map, startWorld, Direction.Down));
        world.Add(player, new Movement(0, MovementMode.Run, rules.RunUnitsPerTick, Moving: false));
        world.Add(player, new VitalsComponent(100, 0, 100, 0));
        world.Add(player, new PlayerProfile(default, ClassId, 0));

        var collision = new MapCatalogCollision(content.Maps);
        var prediction = new PredictionQueue(
            new EntityHandle(1, 1),
            new Position(Map, startWorld, Direction.Down),
            new MapWalls(collision, Map),
            rules);

        var packets = new LossyOrderedChannel<List<MoveCommand>>(NetworkSeed ^ 0x5511_AA22UL, LossPermille, LatencyTicks);
        var snapshots = new LossyOrderedChannel<ServerSnapshot>(NetworkSeed ^ 0xA5A5_5A5AUL, LossPermille, LatencyTicks);
        var duePackets = new List<List<MoveCommand>>();
        var dueSnapshots = new List<ServerSnapshot>();
        var pending = new Queue<MoveCommand>();
        uint serverLastQueued = 0;
        var recent = new List<MoveCommand>(4);
        uint acked = 0;
        uint sequence = 0;
        int waypoint = 0;
        TilePosition lastTile = Start;
        TilePosition nextTile = NextTile(collision, Start, Corners[waypoint]);
        long lastProgressTick = 1;
        WorldPosition startCheck = startWorld;
        int visible = 0;
        int corrections = 0;
        long worstDelta = 0;

        for (var tick = 1; tick <= Ticks; tick++)
        {
            prediction.AdvanceVisual(1000 / Hertz);

            dueSnapshots.Clear();
            snapshots.Deliver(tick, dueSnapshots);
            foreach (ServerSnapshot snapshot in dueSnapshots)
            {
                PredictionReconcileResult reconcile = prediction.Reconcile(snapshot.Position, snapshot.AckInputSequence);
                if (reconcile.DeltaUnits != 0)
                {
                    corrections++;
                    worstDelta = Math.Max(worstDelta, reconcile.DeltaUnits);
                    if (!reconcile.CorrectionStarted)
                    {
                        visible++;
                    }
                }

                if (snapshot.AckInputSequence != 0
                    && (acked == 0 || unchecked((int)(snapshot.AckInputSequence - acked)) > 0))
                {
                    acked = snapshot.AckInputSequence;
                }

                recent.RemoveAll(command => unchecked((int)(command.Sequence - acked)) <= 0);
            }

            WorldPosition here = prediction.Position.World;
            TilePosition tile = here.ToTile();
            if (tile != lastTile)
            {
                lastTile = tile;
                if (tile == Corners[waypoint])
                {
                    waypoint = (waypoint + 1) % Corners.Length;
                }

                nextTile = NextTile(collision, tile, Corners[waypoint]);
            }

            WorldPosition target = nextTile.ToWorldCenter();
            Heading heading = Heading.FromVector(target.X - here.X, target.Y - here.Y);
            sequence++;
            prediction.Predict(PendingCommand.Move(sequence, heading, MovementMode.Run));
            recent.Add(new MoveCommand(player, sequence, heading.Value, MovementMode.Run));
            while (recent.Count > 4)
            {
                recent.RemoveAt(0);
            }

            packets.Send(tick, [.. recent]);

            duePackets.Clear();
            packets.Deliver(tick, duePackets);
            foreach (List<MoveCommand> bundle in duePackets)
            {
                foreach (MoveCommand command in bundle)
                {
                    if (serverLastQueued != 0 && unchecked((int)(command.Sequence - serverLastQueued)) <= 0)
                    {
                        continue;
                    }

                    serverLastQueued = command.Sequence;
                    if (pending.Count >= 8)
                    {
                        pending.Dequeue();
                    }

                    pending.Enqueue(command);
                }
            }

            if (pending.Count > 0)
            {
                boundary.Commands.Add(pending.Dequeue());
            }

            var context = new SystemContext(
                world,
                content,
                new TickContext(new Tick(tick), new TickRate(Hertz), Revision, WorldSeed),
                spatial,
                journal,
                random,
                boundary.Commands,
                boundary.Events,
                boundary.Structural);
            graph.ExecutePhase(SystemPhase.Simulation, in context);
            boundary.Commands.Clear();

            Position authoritative = world.Read<Position>(player);
            uint ack = world.Read<Movement>(player).Sequence;
            snapshots.Send(tick, new ServerSnapshot(authoritative, ack));

            if (authoritative.World != startCheck)
            {
                startCheck = authoritative.World;
                lastProgressTick = tick;
            }

            if (tick - lastProgressTick > Hertz * 20)
            {
                Assert.Fail($"The player stopped moving at tick {tick} near {authoritative.Tile}.");
            }
        }

        Assert.True(packets.Lost > 0, "The movement lane must lose packets.");
        Assert.True(snapshots.Lost > 0, "The snapshot lane must lose packets.");
        Assert.True(visible == 0, string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Visible corrections {visible} of {corrections} (worst delta squared {worstDelta}), packets sent/lost {packets.Sent}/{packets.Lost}, snapshots {snapshots.Sent}/{snapshots.Lost}, final predicted {prediction.Position.World}, server {world.Read<Position>(player).World}, ack {prediction.LastAckedSequence}/{world.Read<Movement>(player).Sequence}."));
    }

    private sealed class ServerSnapshot(Position position, uint ackInputSequence)
    {
        public Position Position { get; } = position;

        public uint AckInputSequence { get; } = ackInputSequence;
    }

    private sealed class LossyOrderedChannel<T>(ulong seed, int lossPermille, int latencyTicks)
    {
        private readonly List<Packet> _packets = [];
        private DeterministicRandom _loss = DeterministicRandom.Create(seed);
        private uint _nextSequence = 1;
        public int Sent { get; private set; }
        public int Lost { get; private set; }

        public void Send(long tick, T payload)
        {
            long attemptTick = tick;
            while (_loss.NextBool(lossPermille, 1000))
            {
                Lost++;
                attemptTick++;
            }
            Sent++;

            _packets.Add(new Packet(_nextSequence++, attemptTick + latencyTicks, payload));
        }

        public void Deliver(long tick, List<T> destination)
        {
            while (_packets.Count > 0 && _packets[0].DeliveryTick <= tick)
            {
                destination.Add(_packets[0].Payload);
                _packets.RemoveAt(0);
            }
        }

        private readonly record struct Packet(uint Sequence, long DeliveryTick, T Payload);
    }

    private static TilePosition NextTile(MapCatalogCollision collision, TilePosition from, TilePosition goal)
    {
        if (from == goal)
        {
            return goal;
        }

        // Breadth-first over the 32x32 tile grid; deterministic neighbour order.
        var previous = new TilePosition[32, 32];
        var seen = new bool[32, 32];
        var queue = new Queue<TilePosition>();
        queue.Enqueue(from);
        seen[from.X, from.Y] = true;
        ReadOnlySpan<(int X, int Y)> steps = [(0, -1), (1, 0), (0, 1), (-1, 0)];

        while (queue.Count > 0)
        {
            TilePosition current = queue.Dequeue();
            if (current == goal)
            {
                break;
            }

            foreach ((int dx, int dy) in steps)
            {
                var next = new TilePosition(current.X + dx, current.Y + dy);
                if (next.X is < 0 or >= 32 || next.Y is < 0 or >= 32 || seen[next.X, next.Y]
                    || collision.IsBlocked(Map, next))
                {
                    continue;
                }

                seen[next.X, next.Y] = true;
                previous[next.X, next.Y] = current;
                queue.Enqueue(next);
            }
        }

        if (!seen[goal.X, goal.Y])
        {
            return goal;
        }

        TilePosition step = goal;
        while (previous[step.X, step.Y] != from)
        {
            step = previous[step.X, step.Y];
        }

        return step;
    }

    private static void RegisterComponents(SimWorld world) =>
        world.Components.RegisterEngineComponents();

    private static ContentSnapshot BuildContent()
    {
        var collision = CollisionMask.Empty;
        for (var x = 0; x < 32; x++)
        {
            collision = collision.WithBlocked(x, 0, true).WithBlocked(x, 31, true);
        }

        for (var y = 0; y < 32; y++)
        {
            collision = collision.WithBlocked(0, y, true).WithBlocked(31, y, true);
        }

        // Four wall blocks cut the outer loop so every lap must turn around their corners.
        collision = Block(collision, 13, 2, 6, 5);
        collision = Block(collision, 25, 13, 5, 6);
        collision = Block(collision, 13, 25, 6, 5);
        collision = Block(collision, 2, 13, 5, 6);
        // A central block breaks up diagonal shortcuts across the room.
        collision = Block(collision, 12, 12, 8, 8);
        // Scattered pillars keep the player sliding along corners.
        collision = Block(collision, 8, 8, 2, 2);
        collision = Block(collision, 22, 8, 2, 2);
        collision = Block(collision, 22, 22, 2, 2);
        collision = Block(collision, 8, 22, 2, 2);

        var coordinate = new ChunkCoord(0, 0);
        ContentHash hash = ContentHash.FromUtf8("prediction-soak-chunk");
        var chunk = new MapChunk(
            coordinate,
            revision: 1,
            hash,
            TileLayer.Empty,
            TileLayer.Empty,
            collision);
        var definition = new MapDefinition
        {
            Id = Map,
            Zone = Zone,
            Name = new LocalizationKey("map.soak.name"),
            Bounds = new TileRect(0, 0, 32, 32),
            Environment = MapEnvironment.Default,
            AssetPalette = [AssetId.Empty],
            Chunks = new ChunkIndex([new ChunkEntry(coordinate, hash)]),
            Revision = 1,
        };
        var map = new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(coordinate, chunk));

        return new ContentSnapshot(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                DefinitionCatalog<ItemDefinition>.Empty,
                DefinitionCatalog<NpcDefinition>.Empty,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty),
            new MapCatalog([map]),
            AssetCatalog.Empty,
            GameRules.Default,
            LocalizationSet.Empty);
    }

    private static CollisionMask Block(CollisionMask mask, int x, int y, int width, int height)
    {
        for (var currentX = x; currentX < x + width; currentX++)
        {
            for (var currentY = y; currentY < y + height; currentY++)
            {
                mask = mask.WithBlocked(currentX, currentY, true);
            }
        }

        return mask;
    }
}
