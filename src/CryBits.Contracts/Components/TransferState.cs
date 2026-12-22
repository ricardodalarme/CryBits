namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The stage of a pending transfer between two zones.
/// </summary>
/// <remarks>
/// The stages are ordered: a transfer moves from <see cref="Requested"/> through <see cref="Ready"/> to
/// <see cref="Committed"/>. The zero value is <see cref="Requested"/>, the state a default component
/// must never be trusted as until a target is assigned.
/// </remarks>
public enum TransferState
{
    /// <summary>The transfer is requested but the target zone has not accepted the entity yet.</summary>
    Requested = 0,

    /// <summary>The target zone is ready to receive the entity.</summary>
    Ready = 1,

    /// <summary>The entity has been committed to the target zone and the source zone can drop it.</summary>
    Committed = 2,
}
