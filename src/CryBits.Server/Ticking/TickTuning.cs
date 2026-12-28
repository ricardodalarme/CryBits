using CryBits.Server.Options;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Setup;
using CryBits.Simulation.Buffers;

namespace CryBits.Server.Ticking;

/// <summary>The bounds and policies of a <see cref="TickLoop"/>; every value has a working default.</summary>
public sealed record TickTuning
{
    /// <summary>The ingress bounds, or <see langword="null"/> for the defaults.</summary>
    public ServerIngressOptions? Ingress { get; init; }

    /// <summary>The client-flow policy, or <see langword="null"/> for the default.</summary>
    public SnapshotClientFlowPolicy? FlowPolicy { get; init; }

    /// <summary>The lifetime alias budget of one observer; aliases are never reused (ADR-057).</summary>
    public int AliasCapacity { get; init; } = InterestManager.DefaultAliasCapacity;

    /// <summary>The per-type capacity of each zone's whole-tick event batch.</summary>
    public int EventBatchCapacity { get; init; } = TickEventAccumulator.DefaultCapacity;
}
