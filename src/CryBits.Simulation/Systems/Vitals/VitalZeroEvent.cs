using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Systems.Vitals;

/// <summary>
/// A content-defined vital pool reached zero for the first time.
/// </summary>
/// <param name="Entity">The entity whose pool reached zero.</param>
/// <param name="Vital">The stable vital key, such as <c>stamina</c>.</param>
/// <param name="Tick">The authoritative tick the pool reached zero.</param>
public readonly record struct VitalZeroEvent(
    EntityHandle Entity,
    FixedString32 Vital,
    Tick Tick);
