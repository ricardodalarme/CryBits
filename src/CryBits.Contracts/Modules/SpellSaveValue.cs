namespace CryBits.Contracts.Modules;

/// <summary>A known spell as saved: what is left of its cooldown, not the tick it ends.</summary>
/// <param name="SpellId">The spell definition identity.</param>
/// <param name="CooldownTicks">Ticks left before it can be cast again.</param>
public sealed record SpellSaveValue(Guid SpellId, long CooldownTicks);
