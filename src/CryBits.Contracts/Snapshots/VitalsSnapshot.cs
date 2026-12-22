namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// The replicated health and mana pools of an entity.
/// </summary>
/// <remarks>
/// The maximums travel with the currents because they change with level, attributes, and equipment. A
/// client must not cache a maximum across snapshots.
/// </remarks>
/// <param name="Hp">The current health points.</param>
/// <param name="Mp">The current mana points.</param>
/// <param name="MaxHp">The maximum health points.</param>
/// <param name="MaxMp">The maximum mana points.</param>
public readonly record struct VitalsSnapshot(int Hp, int Mp, int MaxHp, int MaxMp);
