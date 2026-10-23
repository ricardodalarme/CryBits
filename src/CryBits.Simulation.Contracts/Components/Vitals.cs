namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The health and mana pools of an entity.
/// </summary>
/// <remarks>
/// A default value is a dead entity with no capacity: <see cref="Hp"/> and <see cref="Mp"/> are zero
/// and both maximums are zero, which no system can misinterpret as a live entity.
/// </remarks>
/// <param name="Hp">The current health points.</param>
/// <param name="Mp">The current mana points.</param>
/// <param name="MaxHp">The maximum health points.</param>
/// <param name="MaxMp">The maximum mana points.</param>
public readonly record struct Vitals(int Hp, int Mp, int MaxHp, int MaxMp)
{
    /// <summary>Returns <see langword="true"/> when the entity has no health left.</summary>
    public bool IsDead => Hp <= 0;
}
