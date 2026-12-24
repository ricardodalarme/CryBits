using CryBits.Client.Events;
using CryBits.Contracts.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Client.Screens.Shared;

/// <summary>The NPC or player the local player targets or fights.</summary>
public sealed class PlayerTarget(ScreenContext context) : ScreenPart(context)
{
    /// <summary>How far, in tiles, a target stays selected before it is forgotten.</summary>
    public const int RangeTiles = 12;

    private EntityKey _key = EntityKey.Empty;

    /// <summary>The one of this window list.</summary>
    public static PlayerTarget Of(ScreenContext context) => context.Shared(static c => new PlayerTarget(c));

    /// <summary>The current target, or <see cref="EntityKey.Empty"/> when none.</summary>
    public EntityKey Key => Entity is null ? EntityKey.Empty : _key;

    /// <summary>The current target in the replica, while it lives and is near.</summary>
    public ReplicaEntity? Entity
    {
        get
        {
            if (_key.IsEmpty || Context.Self is not { } self || !IsTargetable(_key, out ReplicaEntity? target))
            {
                return null;
            }

            long range = (long)RangeTiles * WorldUnits.PerTile;
            return InRange(self, target, range * range) ? target : null;
        }
    }

    /// <summary>Selects an NPC or player as the target.</summary>
    /// <param name="key">Its durable identity.</param>
    /// <returns><see langword="true"/> when it is a living NPC or player.</returns>
    public bool Select(EntityKey key)
    {
        if (!IsTargetable(key, out _))
        {
            return false;
        }

        if (_key != key)
        {
            _key = key;
            Context.Changed();
        }

        return true;
    }

    /// <summary>Forgets the target.</summary>
    public void Clear()
    {
        if (_key.IsEmpty)
        {
            return;
        }

        _key = EntityKey.Empty;
        Context.Changed();
    }

    /// <summary>Cycles through the living NPCs and players in range, nearest first.</summary>
    /// <returns><see langword="false"/> when none is near.</returns>
    public bool Cycle()
    {
        var candidates = new List<(EntityKey Key, long Distance)>();
        if (Context.Self is { } self)
        {
            long range = (long)RangeTiles * WorldUnits.PerTile;
            long rangeSquared = range * range;
            foreach (ReplicaEntity entity in Context.World.Entities)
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
            Clear();
            return false;
        }

        int current = candidates.FindIndex(candidate => candidate.Key == _key);
        EntityKey next = candidates[(current + 1) % candidates.Count].Key;
        if (_key != next)
        {
            _key = next;
            Context.Changed();
        }

        return true;
    }

    /// <summary>
    /// Who to attack: the target when it is within <paramref name="reachUnits"/>, otherwise the nearest
    /// living NPC or player within reach.
    /// </summary>
    /// <param name="reachUnits">The reach in world units.</param>
    public ReplicaEntity? ResolveAttack(int reachUnits)
    {
        if (Context.Self is not { } self || reachUnits < 0)
        {
            return null;
        }

        long reachSquared = (long)reachUnits * reachUnits;
        if (Entity is { } selected && InRange(self, selected, reachSquared))
        {
            return selected;
        }

        ReplicaEntity? best = null;
        long bestDistance = reachSquared;
        foreach (ReplicaEntity entity in Context.World.Entities)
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

    /// <inheritdoc />
    public override void BeginFrame()
    {
        if (!_key.IsEmpty && Entity is null)
        {
            Clear();
        }
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        var self = Context.Player.Key;
        switch (raised.Kind)
        {
            // Healing starts no fight and picks no target.
            case ClientEventKind.Damage when (HitOutcome)raised.Detail != HitOutcome.Heal && raised.Subject == self && raised.Target != self:
                Select(raised.Target);
                break;
            case ClientEventKind.Damage when (HitOutcome)raised.Detail != HitOutcome.Heal && raised.Target == self && Key.IsEmpty:
                Select(raised.Subject);
                break;
            case ClientEventKind.ReplicaReset:
                Clear();
                break;
            case ClientEventKind.EntityDied when raised.Subject == self || raised.Subject == _key:
                Clear();
                break;
        }
    }

    private bool IsTargetable(EntityKey key, [NotNullWhen(true)] out ReplicaEntity? target)
    {
        target = null;
        if (key.IsEmpty || key == Context.Player.Key || !Context.World.TryGet(key, out ReplicaEntity? entity))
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
}
