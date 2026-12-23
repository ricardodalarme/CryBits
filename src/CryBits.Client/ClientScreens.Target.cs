using System.Diagnostics.CodeAnalysis;
using CryBits.Client.Interface;
using CryBits.Content.Definitions;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>The current target the HUD shows: the NPC or player targeted or fought, with its live health.</summary>
public sealed partial class ClientScreens
{
    /// <summary>How far, in tiles, a target stays on the HUD before it is forgotten.</summary>
    public const int TargetRangeTiles = 12;

    private EntityKey _targetKey = EntityKey.Empty;

    /// <summary>The current target, or <see cref="EntityKey.Empty"/> when none.</summary>
    public EntityKey TargetKey => CurrentTarget() is null ? EntityKey.Empty : _targetKey;

    /// <summary>Selects the NPC or player the HUD shows as the current target.</summary>
    /// <param name="key">The target's durable identity.</param>
    /// <returns><see langword="true"/> when the entity is a living NPC or player in range.</returns>
    public bool SelectTarget(EntityKey key)
    {
        if (!IsTargetable(key, out _))
        {
            return false;
        }

        if (_targetKey != key)
        {
            _targetKey = key;
            Bindings.Changed();
        }

        return true;
    }

    /// <summary>Forgets the current target and hides the target display.</summary>
    public void ClearTarget()
    {
        if (_targetKey.IsEmpty)
        {
            return;
        }

        _targetKey = EntityKey.Empty;
        Bindings.Changed();
    }

    /// <summary>Cycles through the living NPCs and players in target range, nearest first.</summary>
    /// <returns><see langword="true"/> when a target was selected, or <see langword="false"/> when none is near.</returns>
    public bool CycleTarget()
    {
        var candidates = new List<(EntityKey Key, long Distance)>();
        if (Player is { } self)
        {
            long range = (long)TargetRangeTiles * WorldUnits.PerTile;
            long rangeSquared = range * range;
            foreach (ReplicaEntity entity in _world.Entities)
            {
                if (!IsTargetable(entity.Key, out ReplicaEntity? target) || !InRange(self, target, rangeSquared))
                {
                    continue;
                }

                long x = target.Position.World.X - self.Position.World.X;
                long y = target.Position.World.Y - self.Position.World.Y;
                candidates.Add((entity.Key, (x * x) + (y * y)));
            }
        }

        candidates.Sort(static (left, right) =>
        {
            var byDistance = left.Distance.CompareTo(right.Distance);
            return byDistance != 0 ? byDistance : left.Key.CompareTo(right.Key);
        });
        if (candidates.Count == 0)
        {
            ClearTarget();
            return false;
        }

        int current = candidates.FindIndex(candidate => candidate.Key == _targetKey);
        EntityKey next = candidates[(current + 1) % candidates.Count].Key;
        if (_targetKey != next)
        {
            _targetKey = next;
            Bindings.Changed();
        }

        return true;
    }

    /// <summary>
    /// Chooses the entity to attack: the selected target when it is still targetable and within
    /// <paramref name="reachUnits"/>, otherwise the nearest living NPC or player within reach.
    /// </summary>
    /// <param name="reachUnits">The maximum attack reach in world units.</param>
    /// <returns>The chosen target, or <see langword="null"/> when none is within reach.</returns>
    public ReplicaEntity? ResolveAttackTarget(int reachUnits)
    {
        if (Player is not { } self || reachUnits < 0)
        {
            return null;
        }

        long reachSquared = (long)reachUnits * reachUnits;
        if (CurrentTarget() is { } selected && InRange(self, selected, reachSquared))
        {
            return selected;
        }

        ReplicaEntity? best = null;
        long bestDistance = reachSquared;
        foreach (ReplicaEntity entity in _world.Entities)
        {
            if (!IsTargetable(entity.Key, out ReplicaEntity? candidate))
            {
                continue;
            }

            long x = candidate.Position.World.X - self.Position.World.X;
            long y = candidate.Position.World.Y - self.Position.World.Y;
            long distance = (x * x) + (y * y);
            if (distance <= bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    private void ValidateTarget()
    {
        if (!_targetKey.IsEmpty && CurrentTarget() is null)
        {
            ClearTarget();
        }
    }

    private ReplicaEntity? CurrentTarget()
    {
        if (_targetKey.IsEmpty || Player is not { } self || !IsTargetable(_targetKey, out ReplicaEntity? target))
        {
            return null;
        }

        long range = (long)TargetRangeTiles * WorldUnits.PerTile;
        return InRange(self, target, range * range) ? target : null;
    }

    private bool IsTargetable(EntityKey key, [NotNullWhen(true)] out ReplicaEntity? target)
    {
        target = null;
        if (key.IsEmpty || key == _player.Key || !_world.TryGet(key, out ReplicaEntity? entity))
        {
            return false;
        }

        if (entity.Kind is not (EntityKind.Npc or EntityKind.Player))
        {
            return false;
        }

        if (entity.Vitals.MaxHp <= 0 || entity.Vitals.Hp <= 0)
        {
            return false;
        }

        target = entity;
        return true;
    }

    private static bool InRange(ReplicaEntity self, ReplicaEntity other, long rangeSquared)
    {
        long x = other.Position.World.X - self.Position.World.X;
        long y = other.Position.World.Y - self.Position.World.Y;
        return (x * x) + (y * y) <= rangeSquared;
    }

    private void BindTarget(InterfaceBindings bindings)
    {
        bindings.Values["target.name"] = () => CurrentTarget() is { } target ? TargetName(target) : string.Empty;
        bindings.Values["target.level"] = () => CurrentTarget() is { } target
            ? Format("ui.hud.target_level", "Level {0}", TargetLevel(target))
            : string.Empty;
        bindings.Values["target.health"] = () => CurrentTarget() is { } target
            ? Format("ui.hud.target_health", "Health {0}/{1}", target.Vitals.Hp, target.Vitals.MaxHp)
            : string.Empty;
        bindings.Percents["target.health_percent"] = () => CurrentTarget() is { } target
            ? Percent(target.Vitals.Hp, target.Vitals.MaxHp)
            : 0;
        bindings.Flags["target.visible"] = () => CurrentTarget() is not null;
    }

    private string TargetName(ReplicaEntity target)
    {
        if (target.Npc is { } npc && Content.Definitions.Npcs.TryGet(npc, out NpcDefinition? definition))
        {
            return Text(definition.Name);
        }

        if (target.Profile is { } profile && profile.Name.Length > 0)
        {
            return profile.Name;
        }

        return NameOf(target.Key);
    }

    private static int TargetLevel(ReplicaEntity target) =>
        target.Progression is { Level: > 0 } progression ? progression.Level : 1;
}
