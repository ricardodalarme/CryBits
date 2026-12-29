using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Combat;

/// <summary>Which rule decides who may be hurt.</summary>
public enum HarmRule
{
    /// <summary>
    /// A spell or ground area with a caster: a player's reaches NPCs and any player the fight rules allow;
    /// a monster's reaches players.
    /// </summary>
    Spell = 0,

    /// <summary>A ground area with no source: everyone but the untargetable is opposed.</summary>
    Sourceless = 1,

    /// <summary>
    /// A directly aimed spell: a player's target follows the fight rules and must be a player or an NPC;
    /// a monster's follows <see cref="Factions.MayStrike"/>.
    /// </summary>
    SpellTarget = 2,

    /// <summary>
    /// A weapon sweep: a monster's targets follow <see cref="Factions.MayStrike"/>, a player's are NPCs, and
    /// the fight rules then settle the rest.
    /// </summary>
    Swing = 3,

    /// <summary>
    /// A weapon shot: a monster's targets follow <see cref="Factions.MayStrike"/>, a player's are any
    /// character the fight rules allow.
    /// </summary>
    Shot = 4,

    /// <summary>Only <see cref="FightRules.MayHurt"/> decides, as for a summon or a trap.</summary>
    FightRulesOnly = 5,
}

/// <summary>Which rule decides who may be helped.</summary>
public enum HelpRule
{
    /// <summary>A helpful spell aimed at one chosen character: a player may help any player; a monster any monster.</summary>
    SpellTarget = 0,

    /// <summary>A helpful spell that reaches everyone in an area: a player helps only its party; a monster any monster.</summary>
    SpellArea = 1,

    /// <summary>A ground area: a player helps only its party; a monster any monster; an area without a source helps nobody.</summary>
    Area = 2,
}

/// <summary>How much of the world a shape needs to hold a target.</summary>
public enum ShapeSight
{
    /// <summary>The same map and floors that meet.</summary>
    Floors = 0,

    /// <summary>The same map, floors that meet, and no wall of the ground between them.</summary>
    LineOfSight = 1,
}

/// <summary>
/// The one owner of who may be hurt, who may be helped, and who is inside a shape.
/// </summary>
/// <remarks>
/// <para>
/// Every feature asks here instead of copying the rule. Where two features answer differently today,
/// the answer is a named <see cref="HarmRule"/>, <see cref="HelpRule"/> or <see cref="ShapeSight"/> option
/// rather than a second method.
/// </para>
/// <para>
/// The rules use <see cref="Factions"/>, the parties, <see cref="FightRules"/> and the shared shape tests,
/// and add the map, floor and line-of-sight checks the features share.
/// </para>
/// </remarks>
public static class Targeting
{
    /// <summary>The radius in world units within which a shot or spell can touch a character.</summary>
    internal const int HitRadius = WorldUnits.PerTile / 2;

    /// <summary>
    /// Determines whether one character may be hurt by another.
    /// </summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="world">The world of both characters.</param>
    /// <param name="tick">The running tick.</param>
    /// <param name="source">The character that would do the harm.</param>
    /// <param name="target">The character that would take it.</param>
    /// <param name="parties">The parties, or <see langword="null"/> when the host has none.</param>
    /// <param name="rule">Which feature asks, and so which answer it keeps.</param>
    /// <param name="reason">Why the harm is refused; meaningful when the method returns <see langword="false"/>.</param>
    /// <param name="places">The registered places used to check whether the target is protected while busy.</param>
    /// <returns><see langword="true"/> when the target may be hurt.</returns>
    public static bool MayHarm(
        ContentSnapshot content,
        World world,
        TickContext tick,
        EntityHandle source,
        EntityHandle target,
        IPartyQuery? parties,
        HarmRule rule,
        out CommandRejectionReason reason,
        PlaceRegistry? places = null
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(world);
        reason = CommandRejectionReason.InvalidState;

        if (target.IsNone || !world.Entities.IsAlive(target))
        {
            return false;
        }

        if (source == target && rule != HarmRule.SpellTarget)
        {
            return false;
        }

        if (StatusRules.HasRestriction(content, world, target, StatusRestriction.Untargetable))
        {
            reason = CommandRejectionReason.NotVisible;
            return false;
        }

        switch (rule)
        {
            case HarmRule.Spell:
                if (source.IsNone)
                {
                    return false;
                }

                if (world.Has<NpcState>(source))
                {
                    return world.Has<PlayerProfile>(target);
                }

                return world.Has<NpcState>(target)
                    || (
                        world.Has<PlayerProfile>(target)
                        && FightRules.MayHurt(content, world, tick, source, target, parties, out _, places)
                    );

            case HarmRule.Sourceless:
                return true;

            case HarmRule.SpellTarget:
                if (world.Has<NpcState>(source))
                {
                    if (!Factions.MayStrike(content, world, source, target))
                    {
                        reason = CommandRejectionReason.InvalidState;
                        return false;
                    }

                    return true;
                }

                if (!FightRules.MayHurt(content, world, tick, source, target, parties, out var refusal, places))
                {
                    reason = refusal;
                    return false;
                }

                if (!world.Has<PlayerProfile>(target) && !world.Has<NpcState>(target))
                {
                    reason = CommandRejectionReason.InvalidState;
                    return false;
                }

                return true;

            case HarmRule.Swing:
                if (
                    !(
                        world.Has<NpcState>(source)
                            ? Factions.MayStrike(content, world, source, target)
                            : world.Has<NpcState>(target)
                    )
                )
                {
                    return false;
                }

                return FightRules.MayHurt(content, world, tick, source, target, parties, out reason, places);

            case HarmRule.Shot:
                if (
                    !(
                        world.Has<NpcState>(source)
                            ? Factions.MayStrike(content, world, source, target)
                            : world.Has<NpcState>(target) || world.Has<PlayerProfile>(target)
                    )
                )
                {
                    return false;
                }

                return FightRules.MayHurt(content, world, tick, source, target, parties, out reason, places);

            case HarmRule.FightRulesOnly:
                return FightRules.MayHurt(content, world, tick, source, target, parties, out reason, places);

            default:
                return false;
        }
    }

    /// <summary>Determines whether one character may be helped by another.</summary>
    /// <param name="world">The world of both characters.</param>
    /// <param name="source">The character that would give help.</param>
    /// <param name="target">The character that would receive it.</param>
    /// <param name="parties">The parties, or <see langword="null"/> when the host has none.</param>
    /// <param name="rule">Which feature asks, and so which answer it keeps.</param>
    /// <returns><see langword="true"/> when the target may be helped.</returns>
    public static bool MayHelp(
        World world,
        EntityHandle source,
        EntityHandle target,
        IPartyQuery? parties,
        HelpRule rule
    )
    {
        ArgumentNullException.ThrowIfNull(world);

        if (target == source)
        {
            return true;
        }

        if (rule == HelpRule.Area && source.IsNone)
        {
            return false;
        }

        if (world.Has<NpcState>(source))
        {
            return world.Has<NpcState>(target);
        }

        if (!world.Has<PlayerProfile>(target))
        {
            return false;
        }

        return rule == HelpRule.SpellTarget || InParty(world, parties, source, target);
    }

    /// <summary>Determines whether a target is inside a weapon shape and in line of sight of the attacker.</summary>
    /// <param name="collision">The walls.</param>
    /// <param name="shape">The weapon shape.</param>
    /// <param name="attacker">The attacker's position and facing.</param>
    /// <param name="target">The target's position.</param>
    /// <param name="reach">The reach of the weapon in world units.</param>
    /// <returns><see langword="true"/> when the target is on the same map, inside the shape and in sight.</returns>
    public static bool InShape(
        MapCatalogCollision collision,
        WeaponShape shape,
        in Position attacker,
        in Position target,
        int reach
    )
    {
        ArgumentNullException.ThrowIfNull(collision);
        return attacker.Map == target.Map
            && AttackGeometry.InShape(shape, attacker, target.World, reach)
            && AttackGeometry.HasLineOfSight(collision, attacker, target);
    }

    /// <summary>Determines whether a target is inside an area shape and seen as the rule asks.</summary>
    /// <param name="content">The pinned content snapshot, which carries the floors.</param>
    /// <param name="collision">The walls, needed only for <see cref="ShapeSight.LineOfSight"/>.</param>
    /// <param name="anchor">The shape's anchor position and facing.</param>
    /// <param name="shape">The area shape.</param>
    /// <param name="radiusTiles">Circle radius in tiles.</param>
    /// <param name="lengthTiles">Line and cone length in tiles.</param>
    /// <param name="widthTiles">Line and rectangle width in tiles.</param>
    /// <param name="heightTiles">Rectangle height in tiles.</param>
    /// <param name="target">The target's position.</param>
    /// <param name="sight">Whether floors alone or a clear line of sight are needed.</param>
    /// <param name="slackUnits">Extra radius in world units added to a circle, or zero.</param>
    /// <returns><see langword="true"/> when the target is on the same map, inside the shape and seen.</returns>
    public static bool InShape(
        ContentSnapshot content,
        MapCatalogCollision? collision,
        in Position anchor,
        AreaShape shape,
        int radiusTiles,
        int lengthTiles,
        int widthTiles,
        int heightTiles,
        in Position target,
        ShapeSight sight,
        int slackUnits = 0
    )
    {
        ArgumentNullException.ThrowIfNull(content);

        if (anchor.Map != target.Map || !Floors.Meet(content.Maps, anchor, target))
        {
            return false;
        }

        var inside = shape switch
        {
            AreaShape.Circle => InCircle(anchor.World, target.World, radiusTiles, slackUnits),
            AreaShape.Line => AreaGeometry.InLine(anchor.World, anchor.Facing, target.World, lengthTiles, widthTiles),
            AreaShape.Cone => AreaGeometry.InCone(anchor.World, anchor.Facing, target.World, lengthTiles),
            AreaShape.Rectangle => AreaGeometry.InRectangle(anchor.World, target.World, widthTiles, heightTiles),
            _ => false,
        };

        if (!inside)
        {
            return false;
        }

        if (sight == ShapeSight.Floors)
        {
            return true;
        }

        ArgumentNullException.ThrowIfNull(collision);
        return AttackGeometry.HasLineOfSight(collision, anchor, target);
    }

    /// <summary>Determines whether a spell aimed at a place is within its range and in sight.</summary>
    /// <param name="collision">The walls.</param>
    /// <param name="from">Where the caster stands.</param>
    /// <param name="to">Where the target stands.</param>
    /// <param name="spell">The spell being cast.</param>
    /// <returns><see langword="true"/> when the cast can reach the target.</returns>
    public static bool CanReach(MapCatalogCollision collision, in Position from, in Position to, SpellDefinition spell)
    {
        ArgumentNullException.ThrowIfNull(collision);
        ArgumentNullException.ThrowIfNull(spell);
        return from.Map == to.Map
            && (
                spell.Target == SpellTarget.Direction
                    ? Floors.Meet(collision.Maps, from, to)
                    : Within(
                        from.World,
                        to.World,
                        spell.RangeTiles > 0 ? spell.RangeTiles : Math.Max(spell.RadiusTiles, 1)
                    ) && AttackGeometry.HasLineOfSight(collision, from, to)
            );
    }

    /// <summary>Gets the one-tile step of a cardinal facing.</summary>
    /// <param name="facing">The facing; anything other than the three other cardinals reads as down.</param>
    /// <returns>The horizontal and vertical step.</returns>
    internal static (int X, int Y) Vector(Direction facing) =>
        facing switch
        {
            Direction.Up => (0, -1),
            Direction.Left => (-1, 0),
            Direction.Right => (1, 0),
            _ => (0, 1),
        };

    /// <summary>Determines whether two world positions are no farther apart than a spell's reach.</summary>
    /// <param name="from">The caster's centre.</param>
    /// <param name="to">The target's centre.</param>
    /// <param name="tiles">The reach in tiles.</param>
    /// <returns><see langword="true"/> when the target is within reach.</returns>
    internal static bool Within(WorldPosition from, WorldPosition to, int tiles)
    {
        long dx = to.X - from.X;
        long dy = to.Y - from.Y;
        var reach = ((long)tiles * WorldUnits.PerTile) + HitRadius;
        return (dx * dx) + (dy * dy) <= reach * reach;
    }

    private static bool InCircle(WorldPosition anchor, WorldPosition target, int radiusTiles, int slackUnits)
    {
        var radius = ((long)radiusTiles * WorldUnits.PerTile) + slackUnits;
        var dx = (long)target.X - anchor.X;
        var dy = (long)target.Y - anchor.Y;
        return (dx * dx) + (dy * dy) <= radius * radius;
    }

    private static bool InParty(World world, IPartyQuery? parties, EntityHandle left, EntityHandle right)
    {
        if (parties is null || !parties.TryGetParty(world.Entities.Key(left), out var party))
        {
            return false;
        }

        var other = world.Entities.Key(right);
        for (var index = 0; index < party.MemberCount; index++)
        {
            if (party.MemberAt(index).Equals(other))
            {
                return true;
            }
        }

        return false;
    }
}
