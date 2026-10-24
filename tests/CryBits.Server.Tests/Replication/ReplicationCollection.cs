namespace CryBits.Server.Tests.Replication;

/// <summary>
/// The xUnit collection that owns the replication tests.
/// </summary>
/// <remarks>
/// The replication tests drive complete zone ticks, journal replays, and hundreds of entities. They run
/// sequentially relative to the rest of the suite so they cannot perturb the allocation micro-benchmarks
/// in other packages (the W7-E interest query budget is measured in single tokens of a thousand bytes),
/// and so a failure is never an artifact of another collection's load.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ReplicationCollection
{
    /// <summary>The collection name every replication test class joins.</summary>
    public const string Name = "ServerReplication";
}
