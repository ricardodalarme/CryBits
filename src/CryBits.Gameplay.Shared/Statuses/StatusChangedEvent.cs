using CryBits.Content.Definitions.Statuses;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Statuses;

/// <summary>How an entity's active status changed.</summary>
public enum StatusChangeKind : byte
{
    /// <summary>A new status instance was applied.</summary>
    Applied = 0,

    /// <summary>An existing status was refreshed, extended, or gained stacks.</summary>
    Updated = 1,

    /// <summary>A status expired or was removed.</summary>
    Removed = 2,

    /// <summary>A status application was resisted or blocked by immunity.</summary>
    Resisted = 3,
}

/// <summary>
/// Fact emitted whenever a status effect is applied, updated, removed, or resisted on an entity.
/// </summary>
/// <param name="Target">The entity whose status changed.</param>
/// <param name="Caster">The entity that caused the change, or <see cref="EntityHandle.None"/>.</param>
/// <param name="StatusId">The status definition identity.</param>
/// <param name="Kind">What happened to the status.</param>
/// <param name="Stacks">The resulting stack count (0 when removed or resisted).</param>
/// <param name="Tick">The simulation tick at which the status changed.</param>
public readonly record struct StatusChangedEvent(
    EntityHandle Target,
    EntityHandle Caster,
    ContentId<StatusDefinition> StatusId,
    StatusChangeKind Kind,
    byte Stacks,
    Tick Tick
);
