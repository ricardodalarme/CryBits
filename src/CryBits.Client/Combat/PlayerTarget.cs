using System.Diagnostics.CodeAnalysis;
using CryBits.Client.Events;
using CryBits.Client.Party;
using CryBits.Client.Screens;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Rendering.Views;

namespace CryBits.Client.Combat;

/// <summary>The NPC or player the local player targets or fights.</summary>
public sealed class PlayerTarget(ScreenContext context, PartyRoster party) : ScreenPart(context)
{
    /// <summary>How far, in tiles, a target stays selected before it is forgotten.</summary>
    public const int RangeTiles = 12;

    private readonly PartyRoster _party = party;
    private EntityKey _key = EntityKey.Empty;
    private bool _asAlly;
    private ContentSnapshot? _collisionContent;
    private MapCatalogCollision? _collision;

    /// <summary>The current target, or <see cref="EntityKey.Empty"/> when none.</summary>
    public EntityKey Key => Entity is null ? EntityKey.Empty : _key;

    /// <summary>The current target in the replica, while it lives and is near.</summary>
    public ReplicaEntity? Entity
    {
        get
        {
            if (_key.IsEmpty || Context.Self is not { } self || !IsTargetable(_key, out var target))
            {
                return null;
            }

            var range = (long)RangeTiles * WorldUnits.PerTile;
            return InRange(self, target, range * range) ? target : null;
        }
    }

    /// <summary>Selects an NPC or player as the target.</summary>
    /// <param name="key">Its durable identity.</param>
    /// <returns><see langword="true"/> when it is a living NPC or player.</returns>
    public bool Select(EntityKey key)
    {
        _asAlly = false;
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
        _asAlly = false;
        if (_key.IsEmpty)
        {
            return;
        }

        _key = EntityKey.Empty;
        Context.Changed();
    }

    /// <summary>Whether the target is friendly: anything but a monster that attacks.</summary>
    public bool Friendly => Entity is { } target && !IsMonster(target);

    /// <summary>
    /// Cycles through the living NPCs and players in range that are not in the party: monsters that attack
    /// first, nearest first.
    /// </summary>
    /// <returns><see langword="false"/> when none is near.</returns>
    public bool Cycle() => CycleThrough(Near(entity => !_party.Contains(entity.Key)));

    /// <summary>
    /// Cycles through the party members in range, in party order; without a party, through the players near,
    /// nearest first.
    /// </summary>
    /// <returns><see langword="false"/> when none is near.</returns>
    public bool CycleAlly()
    {
        var near = Near(entity =>
            entity.Kind == EntityKind.Player && (_party.Others.Count == 0 || _party.Contains(entity.Key))
        );
        if (_party.Others.Count > 0)
        {
            // A fixed order, so the same number of presses always reaches the same friend.
            near = [.. _party.Others.Where(near.Contains)];
        }

        var found = CycleThrough(near);
        _asAlly = found;
        return found;
    }

    private List<EntityKey> Near(Func<ReplicaEntity, bool> wanted)
    {
        var candidates = new List<(EntityKey Key, bool Monster, long Distance)>();
        if (Context.Self is { } self)
        {
            var range = (long)RangeTiles * WorldUnits.PerTile;
            var rangeSquared = range * range;
            foreach (var entity in Context.World.Entities)
            {
                if (
                    !IsTargetable(entity.Key, out var target)
                    || !InRange(self, target, rangeSquared)
                    || !wanted(target)
                )
                {
                    continue;
                }

                long x = target.Position.World.X - self.Position.World.X;
                long y = target.Position.World.Y - self.Position.World.Y;
                candidates.Add((entity.Key, IsMonster(target), (x * x) + (y * y)));
            }
        }

        candidates.Sort(
            static (left, right) =>
            {
                if (left.Monster != right.Monster)
                {
                    return left.Monster ? -1 : 1;
                }

                var byDistance = left.Distance.CompareTo(right.Distance);
                return byDistance != 0 ? byDistance : left.Key.CompareTo(right.Key);
            }
        );
        return [.. candidates.Select(static candidate => candidate.Key)];
    }

    private bool CycleThrough(List<EntityKey> candidates)
    {
        if (candidates.Count == 0)
        {
            Clear();
            return false;
        }

        _asAlly = false;
        var next = candidates[(candidates.IndexOf(_key) + 1) % candidates.Count];
        if (_key != next)
        {
            _key = next;
            Context.Changed();
        }

        return true;
    }

    /// <summary>
    /// Who to attack: the target when it is within <paramref name="reachUnits"/> in the attack's shape
    /// and sight, otherwise the nearest living NPC or player that is. Party members are never attacked,
    /// and no player is picked unasked in a safe place.
    /// </summary>
    /// <param name="reachUnits">The reach in world units.</param>
    /// <param name="shape">What the attack reaches; the same shape test the server uses.</param>
    /// <param name="monstersOnly">Whether only monsters are picked unasked, as for a shot with a long reach.</param>
    public ReplicaEntity? ResolveAttack(int reachUnits, WeaponShape shape, bool monstersOnly = false)
    {
        if (Context.Self is not { } self || reachUnits < 0)
        {
            return null;
        }

        var collision = MapCollision();
        if (Entity is { } selected && !Spares(selected.Key) && CanHit(self, selected, shape, reachUnits, collision))
        {
            return selected;
        }

        ReplicaEntity? best = null;
        var bestDistance = long.MaxValue;
        foreach (var entity in Context.World.Entities)
        {
            if (
                !IsTargetable(entity.Key, out var candidate)
                || Spares(entity.Key)
                || IsUnattackable(candidate)
                || (candidate.Kind == EntityKind.Player && Sheltered(self, candidate))
                || (monstersOnly && !IsMonster(candidate))
                || !CanHit(self, candidate, shape, reachUnits, collision)
            )
            {
                continue;
            }

            long x = candidate.Position.World.X - self.Position.World.X;
            long y = candidate.Position.World.Y - self.Position.World.Y;
            var distance = (x * x) + (y * y);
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
        switch (raised)
        {
            // Healing starts no fight and picks no target, and a chosen party member stays chosen.
            case DamageRaised
                when (HitOutcome)raised.Detail != HitOutcome.Heal
                    && raised.Subject == self
                    && raised.Target != self
                    && !_party.Contains(_key)
                    && !_asAlly:
                Select(raised.Target);
                break;
            case DamageRaised when (HitOutcome)raised.Detail != HitOutcome.Heal && raised.Target == self && Key.IsEmpty:
                Select(raised.Subject);
                break;
            case ReplicaResetRaised:
                Clear();
                break;
            case EntityDiedRaised when raised.Subject == self || raised.Subject == _key:
                Clear();
                break;
        }
    }

    private bool IsTargetable(EntityKey key, [NotNullWhen(true)] out ReplicaEntity? target)
    {
        target = null;
        if (key.IsEmpty || key == Context.Player.Key || !Context.World.TryGet(key, out var entity))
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

    // A friend: in the party, or picked with the ally key, which must never turn into a swing at a stranger.
    private bool Spares(EntityKey key) => _party.Contains(key) || (_asAlly && key == _key);

    private bool Sheltered(ReplicaEntity self, ReplicaEntity other)
    {
        if (!Context.Content.Maps.TryGet(Context.World.CurrentMap, out var found))
        {
            return false;
        }

        var map = found.Definition;

        return !SafePlaces.AllowsFighting(map, Context.Content.Rules.FairPlay)
            || SafePlaces.Contains(map, self.Position.World)
            || SafePlaces.Contains(map, other.Position.World);
    }

    private bool IsUnattackable(ReplicaEntity entity) =>
        entity.Npc is { } npc
        && Context.Content.Definitions.Npcs.TryGet(npc, out var definition)
        && definition.Unattackable;

    private bool IsMonster(ReplicaEntity entity) =>
        entity.Npc is { } npc
        && Context.Content.Definitions.Npcs.TryGet(npc, out var definition)
        && definition.Behavior != NpcBehavior.Idle;

    private bool InRange(ReplicaEntity self, ReplicaEntity other, long rangeSquared)
    {
        var map = Context.World.CurrentMap;
        if (!Floors.Meet(Context.Content.Maps, Place(map, self), Place(map, other)))
        {
            return false;
        }

        long x = other.Position.World.X - self.Position.World.X;
        long y = other.Position.World.Y - self.Position.World.Y;
        return (x * x) + (y * y) <= rangeSquared;
    }

    private bool CanHit(
        ReplicaEntity self,
        ReplicaEntity other,
        WeaponShape shape,
        int reachUnits,
        MapCatalogCollision collision
    )
    {
        var map = Context.World.CurrentMap;
        var from = Place(map, self);
        var to = Place(map, other);
        return from.Map == to.Map
            && AttackGeometry.CanAim(shape, from, to, reachUnits)
            && AttackGeometry.HasLineOfSight(collision, from, to);
    }

    private MapCatalogCollision MapCollision()
    {
        var content = Context.Content;
        if (!ReferenceEquals(_collisionContent, content) || _collision is null)
        {
            _collisionContent = content;
            _collision = new MapCatalogCollision(content.Maps);
        }

        return _collision;
    }

    private static Position Place(MapId map, ReplicaEntity entity) =>
        new(map, entity.Position.World, Direction.None, entity.Position.Floor);
}
