namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// Describes how a component crosses the authority boundary and whether it survives a restart.
/// </summary>
/// <remarks>
/// <see cref="Replicated"/> and <see cref="ServerOnly"/> are mutually exclusive: every component is
/// either visible to clients or it is not. <c>ComponentSchemaCatalog.Validate</c> enforces that
/// rule.
/// </remarks>
[Flags]
public enum ComponentFlags
{
    /// <summary>The component carries no policy. It is neither replicated nor persisted.</summary>
    None = 0,

    /// <summary>The component is part of the replicated entity state visible to clients.</summary>
    Replicated = 1 << 0,

    /// <summary>The component never leaves the authoritative process, for example because it holds process-local handles.</summary>
    ServerOnly = 1 << 1,

    /// <summary>The component is part of a durable save and must be restored after a restart.</summary>
    Persistent = 1 << 2,
}
