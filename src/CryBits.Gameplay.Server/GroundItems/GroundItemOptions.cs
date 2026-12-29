namespace CryBits.Gameplay.Server.GroundItems;

/// <summary>Configures the lifetime of ground item stacks for a zone.</summary>
/// <param name="DespawnTicks">The lifetime of a ground stack in ticks, or zero when stacks never expire.</param>
public sealed record GroundItemOptions(int DespawnTicks = GroundItemSystem.DefaultDespawnTicks);
