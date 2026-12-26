using CryBits.Contracts.Characters;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Progression;
using CryBits.Simulation.Common;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using ProgressionComponent = CryBits.Contracts.Progression.ProgressionState;
using VitalsComponent = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Simulation.Progression;

/// <summary>The rules of changing class and of taking stat points back.</summary>
internal static class ClassChange
{
    /// <summary>Whether a player may change into a class right now.</summary>
    internal static bool Allows(
        World world,
        ContentSnapshot content,
        EntityHandle handle,
        ContentId<ClassDefinition> target) =>
        world.Has<PlayerProfile>(handle)
        && world.Has<ProgressionComponent>(handle)
        && world.Has<VitalsComponent>(handle)
        && content.Definitions.Classes.TryGet(target, out var definition)
        && world.Read<PlayerProfile>(handle).Class is var current
        && current != target
        && (definition.ParentClass is not { } parent || parent == current)
        && world.Read<ProgressionComponent>(handle).Level >= definition.RequiredLevel
        && !(world.Has<PendingLevelReward>(handle) && world.Read<PendingLevelReward>(handle).Level > 0);

    /// <summary>Changes the class of a player; does nothing and returns <see langword="false"/> when not allowed.</summary>
    internal static bool TryApply(
        World world,
        ContentSnapshot content,
        EntityHandle handle,
        ContentId<ClassDefinition> target)
    {
        if (!Allows(world, content, handle, target))
        {
            return false;
        }

        var profile = world.Read<PlayerProfile>(handle);
        var definition = content.Definitions.Classes.Get(target);
        content.Definitions.Classes.TryGet(profile.Class, out var previous);
        var progression = world.Read<ProgressionComponent>(handle);
        var rules = content.Rules.Progression;

        if (definition.KeepLevelOnChange)
        {
            progression = progression with { Experience = CarryExperience(rules, previous, definition, progression) };
            if (definition.ResetStatsOnChange)
            {
                progression = Refund(progression);
            }
        }
        else
        {
            // Starting over keeps nothing of the old levels, and their rewards are not paid a second time.
            RememberRewarded(world, handle, progression.Level);
            progression = Refund(progression) with { Level = 1, Experience = 0, StatPoints = 0 };
        }

        using (var write = world.Write<PlayerProfile>(handle))
        {
            write.Value = profile with { Class = target };
        }

        if (world.Has<Appearance>(handle))
        {
            using var write = world.Write<Appearance>(handle);
            write.Value = write.Value with
            {
                Sprite = definition.Sprite,
                Look = definition.Looks.IsEmpty ? default : definition.Looks[0].Id,
            };
        }

        using (var write = world.Write<ProgressionComponent>(handle))
        {
            write.Value = progression;
        }

        Recompute(world, content, handle);
        return true;
    }

    private static void RememberRewarded(World world, EntityHandle handle, int level)
    {
        var reached = (ushort)Math.Min(level, ushort.MaxValue);
        if (!world.Has<PendingLevelReward>(handle))
        {
            world.Add(handle, new PendingLevelReward(0, Rewarded: reached));
        }
        else if (world.Read<PendingLevelReward>(handle).Rewarded < reached)
        {
            using var write = world.Write<PendingLevelReward>(handle);
            write.Value = write.Value with { Rewarded = reached };
        }
    }

    /// <summary>Moves every allocated point back to the unspent points.</summary>
    internal static ProgressionComponent Refund(in ProgressionComponent progression)
    {
        var spent = (long)progression.Strength + progression.Endurance + progression.Intelligence
            + progression.Agility + progression.Will;
        for (var index = 0; index < StatValues.Capacity; index++)
        {
            spent += progression.CustomStats.Get(index);
        }

        return progression with
        {
            StatPoints = (int)Math.Min(int.MaxValue, progression.StatPoints + spent),
            Strength = 0,
            Endurance = 0,
            Intelligence = 0,
            Agility = 0,
            Will = 0,
            CustomStats = default,
        };
    }

    /// <summary>Re-derives the maximum pools after class or points changed.</summary>
    internal static void Recompute(World world, ContentSnapshot content, EntityHandle handle)
    {
        var vitals = world.Read<VitalsComponent>(handle);
        var equipment = world.Has<EquipmentState>(handle) ? world.Read<EquipmentState>(handle) : EquipmentState.Empty;
        if (DerivedVitals.TryRecompute(
                content,
                world.Read<PlayerProfile>(handle),
                world.Read<ProgressionComponent>(handle),
                equipment,
                vitals,
                out var updated)
            && !updated.Equals(vitals))
        {
            using var write = world.Write<VitalsComponent>(handle);
            write.Value = updated;
        }
    }

    // The same share of the way through the level, measured on the new class's curve.
    private static long CarryExperience(
        in ProgressionRules rules,
        ClassDefinition? from,
        ClassDefinition to,
        in ProgressionComponent progression)
    {
        var level = progression.Level;
        var oldStart = ExperienceCurve.ExperienceForLevel(rules, from, level);
        var oldSpan = ExperienceCurve.ExperienceForLevel(rules, from, level + 1) - oldStart;
        var newStart = ExperienceCurve.ExperienceForLevel(rules, to, level);
        var newSpan = ExperienceCurve.ExperienceForLevel(rules, to, level + 1) - newStart;
        if (oldSpan <= 0 || newSpan <= 0)
        {
            return newStart;
        }

        var done = Math.Clamp(progression.Experience - oldStart, 0, oldSpan - 1);
        return newStart + (long)((Int128)done * newSpan / oldSpan);
    }
}
