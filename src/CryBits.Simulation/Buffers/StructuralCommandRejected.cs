using CryBits.Core.Ids;

namespace CryBits.Simulation.Buffers;

/// <summary>
/// Why a structural command was rejected at the phase boundary.
/// </summary>
public enum StructuralCommandRejectionReason : byte
{
    /// <summary>The command was applied and nothing was rejected.</summary>
    None = 0,

    /// <summary>A spawn carried an empty entity key.</summary>
    EmptyKey = 1,

    /// <summary>The entity handle was stale, destroyed earlier in the same batch, or never existed.</summary>
    DeadEntity = 2,

    /// <summary>The entity already owns the component the command tried to add.</summary>
    DuplicateComponent = 3,

    /// <summary>The entity does not own the component the command tried to remove.</summary>
    MissingComponent = 4,

    /// <summary>The component type is not registered in the world.</summary>
    UnknownComponent = 5,

    /// <summary>
    /// The component identity has no removal route in this buffer because it is outside the published
    /// component catalog.
    /// </summary>
    UnsupportedComponent = 6,

    /// <summary>
    /// A spawn reused an entity key that an earlier spawn of the same applied batch already used.
    /// </summary>
    /// <remarks>
    /// Uniqueness across phases and ticks is not checked here: the world keeps no key index, so the
    /// spawner and ingress own that obligation. This reason only guarantees that one applied batch cannot
    /// create two entities with the same key.
    /// </remarks>
    DuplicateKey = 7,
}

/// <summary>
/// A fact: a structural command could not be applied at the phase boundary.
/// </summary>
/// <remarks>
/// <para>
/// Rejections are recorded, never thrown: an invalid structural command must not abort a tick. The
/// scheduler boundary keeps the facts of the whole tick, in recording order, until the host clears them,
/// so a host forwards them to diagnostics or to the event stream after the tick and none of the phase
/// batches is lost.
/// </para>
/// <para>
/// The record carries the command position inside its batch so a rejected batch can be reproduced
/// exactly. Batches are applied once per phase and the sequence restarts at zero for each of them, so the
/// sequence orders facts inside a batch and the list order orders facts across batches. Every value is a
/// value type, so recording a rejection allocates nothing beyond the growth of the rejection list.
/// </para>
/// </remarks>
/// <param name="Command">The kind of structural command that was rejected.</param>
/// <param name="Handle">The entity handle the command addressed, or <see cref="EntityHandle.None"/> for a spawn.</param>
/// <param name="Key">The entity key of a rejected spawn, or <see cref="EntityKey.Empty"/>.</param>
/// <param name="ComponentId">
/// The component identity the command addressed. It is zero when no identity is available, which happens
/// for a spawn or destroy and for an add of a component type the world never registered.
/// </param>
/// <param name="Reason">The structured cause of the rejection.</param>
/// <param name="Sequence">The position of the command inside its applied batch, starting at zero.</param>
public readonly record struct StructuralCommandRejected(
    StructuralCommandKind Command,
    EntityHandle Handle,
    EntityKey Key,
    ushort ComponentId,
    StructuralCommandRejectionReason Reason,
    int Sequence
);
