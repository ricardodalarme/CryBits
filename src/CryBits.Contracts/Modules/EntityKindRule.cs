using CryBits.Core.Collections;

namespace CryBits.Contracts.Modules;

/// <summary>How an entity kind is recognised and what its spawn must carry.</summary>
/// <param name="Kind">The wire kind.</param>
/// <param name="Marker">The component whose presence marks an entity of this kind.</param>
/// <param name="Required">The components a spawn of this kind must carry.</param>
public readonly record struct EntityKindRule(EntityKind Kind, ushort Marker, BitSet256 Required);
