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
