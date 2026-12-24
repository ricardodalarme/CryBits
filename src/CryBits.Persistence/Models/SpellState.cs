namespace CryBits.Persistence.Models;

/// <summary>A known spell in a durable character document.</summary>
/// <param name="SpellId">The spell definition identity.</param>
/// <param name="CooldownTicks">Ticks left before it can be cast again.</param>
public sealed record SpellState(Guid SpellId, long CooldownTicks);
