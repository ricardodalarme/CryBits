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
}

/// <summary>
/// A fact: a structural command could not be applied at the phase boundary.
/// </summary>
/// <remarks>
/// <para>
/// Rejections are recorded, never thrown: an invalid structural command must not abort a tick. The
/// scheduler boundary exposes the facts of the last <see cref="StructuralCommandBuffer.Apply"/> call in
/// insertion order, and a host forwards them to diagnostics or to the event stream.
/// </para>
/// <para>
/// The record carries the command position inside the batch so a rejected batch can be reproduced
/// exactly, and every value is a value type, so recording a rejection allocates nothing beyond the growth
/// of the rejection list.
/// </para>
/// </remarks>
/// <param name="Command">The kind of structural command that was rejected.</param>
/// <param name="Handle">The entity handle the command addressed, or <see cref="EntityHandle.None"/> for a spawn.</param>
/// <param name="Key">The entity key of a rejected spawn, or <see cref="EntityKey.Empty"/>.</param>
/// <param name="ComponentId">The component identity the command addressed, or zero.</param>
/// <param name="Reason">The structured cause of the rejection.</param>
/// <param name="Sequence">The position of the command inside the applied batch, starting at zero.</param>
public readonly record struct StructuralCommandRejected(
    StructuralCommandKind Command,
    EntityHandle Handle,
    EntityKey Key,
    ushort ComponentId,
    StructuralCommandRejectionReason Reason,
    int Sequence);
