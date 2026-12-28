using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Simulation.Ecs;
using System.Collections.Immutable;

namespace CryBits.Gameplay.Server.Areas;

/// <summary>
/// Decides which observers may see a trap area. Owner and party members see their own traps; everyone
/// else sees one only within its detection radius when they have its detection status or enough of its
/// perception stat. A trap whose owner is invisible is visible only to the owner.
/// </summary>
public static class TrapSight
{
    /// <summary>Whether a trap entity must be hidden from one observer.</summary>
    /// <param name="content">The pinned content, or <see langword="null"/> when none is pinned.</param>
    /// <param name="world">The zone world.</param>
    /// <param name="viewer">The observer's character handle, or none.</param>
    /// <param name="partyKeys">The durable keys of the viewer's party members, sorted.</param>
    /// <param name="entity">The candidate entity.</param>
    /// <returns><see langword="true"/> when the entity is a trap the viewer must not see.</returns>
    public static bool Hidden(
        ContentSnapshot? content,
        World world,
        EntityHandle viewer,
        ReadOnlySpan<EntityKey> partyKeys,
        EntityHandle entity)
    {
        if (content is null
            || !world.Components.TryGet<AreaState>(out _)
            || !world.Entities.IsAlive(entity)
            || !world.Has<AreaState>(entity)
            || !content.Definitions.Areas.TryGet(world.Read<AreaState>(entity).Definition, out var area)
            || !area.IsTrap)
        {
            return false;
        }

        var state = world.Read<AreaState>(entity);
        var source = state.Source;
        if (source == viewer)
        {
            return false;
        }

        if (source.IsNone || !world.Entities.IsAlive(source))
        {
            return true;
        }

        if (StatusRules.HasRestriction(content, world, source, StatusRestriction.Invisible))
        {
            return true;
        }

        if (!world.Entities.IsAlive(viewer))
        {
            return true;
        }

        var sourceKey = world.Entities.Key(source);
        for (var index = 0; index < partyKeys.Length; index++)
        {
            if (partyKeys[index].Equals(sourceKey))
            {
                return false;
            }
        }

        return !CanDetect(content, world, viewer, entity, state, area);
    }

    private static bool CanDetect(
        ContentSnapshot content,
        World world,
        EntityHandle viewer,
        EntityHandle trap,
        in AreaState state,
        AreaDefinition definition)
    {
        if (!world.Has<Position>(viewer) || !world.Has<Position>(trap))
        {
            return false;
        }

        var viewerPosition = world.Read<Position>(viewer);
        var trapPosition = world.Read<Position>(trap);
        if (viewerPosition.Map != trapPosition.Map || viewerPosition.Floor != trapPosition.Floor)
        {
            return false;
        }

        long dx = (long)viewerPosition.World.X - trapPosition.World.X;
        long dy = (long)viewerPosition.World.Y - trapPosition.World.Y;
        long radius = (long)definition.DetectionRadiusTiles * WorldUnits.PerTile;
        if ((dx * dx) + (dy * dy) > radius * radius)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(definition.DetectionStatusKey)
            && StatusRules.HasStatus(content, world, viewer, definition.DetectionStatusKey))
        {
            return true;
        }

        if (definition.PerceptionDifficulty <= 0 || string.IsNullOrWhiteSpace(definition.PerceptionStatKey))
        {
            return false;
        }

        return ResolveStat(content, world, viewer, definition.PerceptionStatKey) >= definition.PerceptionDifficulty;
    }

    private static int ResolveStat(ContentSnapshot content, World world, EntityHandle entity, string key) =>
        DerivedVitals.ResolveStat(content, world, entity, key);

}
