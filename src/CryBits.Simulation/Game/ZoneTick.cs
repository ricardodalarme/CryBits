using CryBits.Content.Catalogs;
using CryBits.Core.Time;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.State;

namespace CryBits.Simulation.Game;

/// <summary>Why a zone tick did not complete. The zone's world is unusable and must be discarded.</summary>
/// <param name="Exception">
/// What was thrown; <see cref="SystemGraph.FaultedSystemKey"/> in its data names the system when known.
/// </param>
/// <param name="Committed">
/// Whether the tick had already committed its change frame, so that only its staged effects failed.
/// </param>
public readonly record struct ZoneFault(Exception Exception, bool Committed)
{
    /// <summary>Gets the name of the system or step that failed.</summary>
    public object System =>
        Exception.Data[SystemGraph.FaultedSystemKey] ?? (Committed ? "PersistenceCommit" : "unknown");
}

/// <summary>Runs one zone for one tick: the one place a zone tick commits or is cancelled.</summary>
public static class ZoneTick
{
    /// <summary>Runs the zone's systems and commits the tick and its staged effects, or cancels it.</summary>
    /// <param name="plan">The zone, its system graph and its phase boundary.</param>
    /// <param name="context">What the tick declares to the systems.</param>
    /// <param name="content">The content the zone pins for the tick.</param>
    /// <param name="effects">The durable side of the tick, or <see langword="null"/> when there is none.</param>
    /// <param name="fault">Why the tick was cancelled, when it was.</param>
    /// <param name="shared">The state outside the zone that a cancelled tick must not keep writes in.</param>
    /// <returns><see langword="true"/> when the tick and its effects committed.</returns>
    /// <remarks>
    /// A cancelled tick's zone is not rolled back: the change frame is not committed, the staged effects are
    /// dropped and the caller discards the zone (ADR-069). The <paramref name="shared"/> state outlives the
    /// zone, so its writes are undone.
    /// </remarks>
    public static bool TryRun(
        ZoneTickPlan plan,
        in TickContext context,
        ContentSnapshot content,
        IZoneEffects? effects,
        out ZoneFault fault,
        IReadOnlyList<ITickUndo>? shared = null
    )
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(content);
        fault = default;
        var zone = plan.Zone;
        var boundary = plan.Boundary;

        for (var index = 0; index < shared?.Count; index++)
        {
            shared[index].Mark();
        }

        try
        {
            effects?.BeginZoneEffects(zone.Id);
            zone.BeginTick(context.Tick, content);
            boundary.BeginTick();

            var system = new SystemContext(
                zone.World,
                zone.Content,
                context,
                zone.Spatial,
                zone.Random,
                boundary.Commands,
                boundary.Events,
                boundary.Structural
            );

            plan.Graph.Execute(in system);
            boundary.Commands.Clear();

            // Refusals surface here, while the tick can still be aborted with zero durable effects.
            effects?.PrepareZoneEffects();

            try
            {
                zone.EndTick();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                exception.Data[SystemGraph.FaultedSystemKey] ??= nameof(Zones.ZoneState.EndTick);
                throw;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Abort, never repair: a half-run tick must not be replicated, joined from or saved. Reset drops the
            // phase buffers, including unapplied structural commands, and AbortTick raises the change epoch.
            effects?.DiscardZoneEffects();
            boundary.Reset();
            if (zone.IsTickOpen)
            {
                zone.AbortTick();
            }

            Undo(shared);
            fault = new ZoneFault(exception, Committed: false);
            return false;
        }

        // The change frame is the commit point, so a refusal here cannot abort: the zone is discarded.
        try
        {
            effects?.CommitZoneEffects();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            effects?.DiscardZoneEffects();
            Undo(shared);
            fault = new ZoneFault(exception, Committed: true);
            return false;
        }

        return true;
    }

    private static void Undo(IReadOnlyList<ITickUndo>? shared)
    {
        for (var index = 0; index < shared?.Count; index++)
        {
            shared[index].Undo();
        }
    }
}
