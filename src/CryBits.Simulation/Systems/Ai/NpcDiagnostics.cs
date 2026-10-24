using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Movement.Paths;
using System.Diagnostics;

namespace CryBits.Simulation.Systems.Ai;

/// <summary>
/// Guarded trace diagnostics for the NPC planning systems.
/// </summary>
/// <remarks>
/// The guard checks whether any trace listener is attached before a message is formatted. A production
/// host normally installs no listener, so the failure path costs one collection count and allocates
/// nothing; a debugging host that attaches a listener gets the full message. The diagnostics never
/// influence a decision and are not authoritative state.
/// </remarks>
internal static class NpcDiagnostics
{
    /// <summary>Reports a queued path step that is blocked from the tile it would start on.</summary>
    /// <param name="handle">The NPC whose path was cleared.</param>
    /// <param name="map">The map of the blocked step.</param>
    /// <param name="origin">The tile the step would start from.</param>
    /// <param name="direction">The blocked direction.</param>
    internal static void BlockedStep(
        EntityHandle handle,
        MapId map,
        TilePosition origin,
        Direction direction)
    {
        if (Trace.Listeners.Count == 0)
        {
            return;
        }

        Trace.TraceWarning(
            FormattableString.Invariant(
                $"NPC {handle} has a blocked path step {direction} from {map} {origin}; the path is cleared."));
    }

    /// <summary>Reports a route the brain could not plan.</summary>
    /// <param name="handle">The NPC whose plan failed.</param>
    /// <param name="definition">The definition the NPC belongs to.</param>
    /// <param name="reason">The pathfinder failure reason.</param>
    internal static void PlanFailed(
        EntityHandle handle,
        ContentId<NpcDefinition> definition,
        PathFailureReason reason)
    {
        if (Trace.Listeners.Count == 0)
        {
            return;
        }

        Trace.TraceWarning(
            FormattableString.Invariant(
                $"NPC {handle} ({definition.Value}) could not plan a path: {reason}."));
    }
}
