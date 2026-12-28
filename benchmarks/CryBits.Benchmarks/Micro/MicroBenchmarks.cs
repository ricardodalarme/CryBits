using BenchmarkDotNet.Attributes;
using CryBits.Benchmarks.Load;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Registration;
using CryBits.Server.Replication.Snapshots;
using CryBits.Simulation.Modules;

namespace CryBits.Benchmarks.Micro;

/// <summary>One server tick with 200 spread players walking, including snapshots.</summary>
[InProcess]
[MemoryDiagnoser]
public class TickBenchmarks
{
    private LoadWorld _walk = null!;
    private LoadWorld _fight = null!;

    /// <summary>Builds the worlds.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _walk = LoadWorld.CreateAsync(new LoadScenario(200, Clustered: false, 0, 0)).GetAwaiter().GetResult();
        _fight = LoadWorld.CreateAsync(new LoadScenario(50, Clustered: true, 0, 0)).GetAwaiter().GetResult();
    }

    /// <summary>Releases the worlds.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        _walk.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _fight.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    /// <summary>One tick of walking players.</summary>
    [Benchmark]
    public void Tick200Walking()
    {
        _walk.QueueMoves();
        _walk.ExecuteTick();
        _walk.Acknowledge();
    }

    /// <summary>One tick of 50 players in one place attacking each other.</summary>
    [Benchmark]
    public void Tick50Fighting()
    {
        _fight.QueueAttacks();
        _fight.ExecuteTick();
        _fight.Acknowledge();
    }
}

/// <summary>The interest query and keyframe encoding of one observer who sees 200 players.</summary>
[InProcess]
[MemoryDiagnoser]
public class ReplicationBenchmarks
{
    private readonly List<EntityHandle> _visible = [];
    private LoadWorld _world = null!;
    private SnapshotBuilder _builder = null!;

    /// <summary>Builds the world.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _world = LoadWorld.CreateAsync(new LoadScenario(200, Clustered: true, 0, 0)).GetAwaiter().GetResult();
        _builder = new SnapshotBuilder(_world.Zone, new SnapshotProjection(RpgServer.CreateDefaultGame().Server()));
    }

    /// <summary>Releases the world.</summary>
    [GlobalCleanup]
    public void Cleanup() => _world.DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>One interest query.</summary>
    /// <returns>The visible count.</returns>
    [Benchmark]
    public int InterestQuery() => _world.Interest.Query(_world.FirstSession, _visible);

    /// <summary>One full snapshot of everything the observer sees.</summary>
    /// <returns>The encoded size.</returns>
    [Benchmark]
    public int SnapshotKeyframe()
    {
        if (!_world.Interest.TryGetObserver(_world.FirstSession, out var observer))
        {
            throw new InvalidOperationException("The observer is gone.");
        }

        var result = _builder.Build(observer);
        _builder.Release(_world.FirstSession);
        return result.BytesUsed;
    }
}

/// <summary>One movement kernel step through open ground with a wall on every eighth tile.</summary>
[InProcess]
[MemoryDiagnoser]
public class MovementBenchmarks
{
    private readonly BodyBox _body = CharacterBody.Box;

    /// <summary>Moves one body for one tick.</summary>
    /// <returns>The new position.</returns>
    [Benchmark]
    public MoveResult Move() =>
        FreeMovementKernel.Move(
            new Pillars(),
            new TilePosition(3, 3).ToWorldCenter(),
            _body,
            Heading.Right,
            FreeMovementKernel.MaxSpeed,
            CharacterBody.CornerNudge
        );

    private readonly struct Pillars : IWallGrid
    {
        public bool IsSolid(TilePosition tile) => tile.X % 8 == 0 && tile.Y % 8 == 0;
    }
}

/// <summary>Loading the sample game's published content bundle, maps included.</summary>
[InProcess]
[MemoryDiagnoser]
public class ContentBenchmarks
{
    private byte[] _bundle = [];
    private ContentHash _schema;

    /// <summary>Compiles the sample game once.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CryBits.slnx")))
        {
            root = root.Parent;
        }

        var sample = Path.Combine(
            root?.FullName ?? throw new InvalidOperationException("Run from the repository."),
            "samples",
            "StarterGame"
        );
        var output = Path.Combine(Path.GetTempPath(), "crybits-bench", "content.cbz");
        var compiled = ContentCompiler.Compile(
            new ContentCompileRequest(
                sample,
                Path.Combine(sample, "assets"),
                ContentRevision.New(),
                ContentSchemaVersion.Current,
                Strict: true,
                output
            )
        );
        if (!compiled.Success)
        {
            throw new InvalidOperationException("The sample game did not compile.");
        }

        _bundle = File.ReadAllBytes(output);
        _schema = ContentSchemaIdentity.Compute(ContentSchemaVersion.Current);
    }

    /// <summary>Decodes the bundle.</summary>
    /// <returns>Whether it decoded.</returns>
    [Benchmark]
    public bool LoadContent() => ContentBundleSnapshotReader.Read(_bundle, _schema).Success;
}
