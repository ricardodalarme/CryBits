using CryBits.Core.Collections;

namespace CryBits.Simulation.Ecs;

/// <summary>The components the running system declared it writes.</summary>
internal sealed class WriteGuard(Type system, BitSet256 allowed)
{
    private readonly BitSet256 _allowed = allowed;

    public void Check(IComponentColumn column)
    {
        if (!_allowed.Has(column.Id))
        {
            throw new InvalidOperationException(
                $"The system {system.Name} changed {column.ComponentType.Name} without declaring it. "
                    + $"Add typeof({column.ComponentType.Name}) to Writes on its [System] attribute."
            );
        }
    }
}
