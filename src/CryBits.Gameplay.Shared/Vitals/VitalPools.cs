using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Vitals;

/// <summary>
/// The health and mana pools of an entity.
/// </summary>
/// <remarks>
/// <para>
/// A default value is a dead entity with no capacity: <see cref="Hp"/> and <see cref="Mp"/> are zero
/// and both maximums are zero, which no system can misinterpret as a live entity.
/// </para>
/// <para>
/// This type name deliberately mirrors <see cref="CryBits.Content.Definitions.Vitals"/>, which carries
/// the definition-time vital pool of a class or NPC. They are different types on purpose: the content
/// definition is immutable authored data, while this component is the mutable runtime pool. Files that
/// need both use an XML documentation alias (<c>using VitalPools = CryBits.Gameplay.Shared.Vitals.VitalPools;</c>)
/// and refer to the content type by its namespace. Do not rename either type.
/// </para>
/// </remarks>
/// <param name="Hp">The current health points.</param>
/// <param name="Mp">The current mana points.</param>
/// <param name="MaxHp">The maximum health points.</param>
/// <param name="MaxMp">The maximum mana points.</param>
[Component("rpg.vitals", Saved = true, Version = 1, SeenBy = Audience.Everyone)]
public readonly record struct VitalPools(int Hp, int Mp, int MaxHp, int MaxMp)
{
    /// <summary>Returns <see langword="true"/> when the entity has no health left.</summary>
    public bool IsDead => Hp <= 0;
}
