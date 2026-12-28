using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>Resolves the options every effect shares: who receives it and which amount it carries.</summary>
internal static class EffectResolution
{
    /// <summary>Appends the entities one request reaches, in a stable order.</summary>
    internal static void Recipients(
        World world,
        MapCatalog maps,
        IPartyQuery? parties,
        in EffectRequest request,
        List<EntityHandle> recipients
    )
    {
        recipients.Clear();
        var user = request.Source.IsNone ? request.Target : request.Source;
        switch (request.Effect.Target)
        {
            case EffectTarget.Target:
                Add(world, request.Target, recipients);
                break;
            case EffectTarget.Self:
                Add(world, user, recipients);
                break;
            case EffectTarget.Party:
                AddParty(world, parties, user, recipients);
                break;
            default:
                AddArea(world, maps, user, request.Effect, recipients);
                break;
        }
    }

    /// <summary>Returns the effect with its amount replaced by the value of its formula.</summary>
    internal static Effect WithAmount(Effect effect, long value)
    {
        var amount = (int)Math.Clamp(value, int.MinValue, int.MaxValue);
        return effect switch
        {
            DamageEffect damage => damage with { Amount = amount },
            HealEffect heal => heal with { Amount = amount },
            ChangeVitalEffect change => change with { Amount = amount },
            DrainEffect drain => drain with { Amount = amount },
            GiveItemEffect give => give with { Amount = amount },
            TakeItemEffect take => take with { Amount = amount },
            GiveExperienceEffect experience => experience with { Amount = amount },
            GiveStatPointsEffect points => points with { Amount = amount },
            SetVariableEffect variable => variable with { Value = value },
            _ => effect,
        };
    }

    private static void Add(World world, EntityHandle entity, List<EntityHandle> recipients)
    {
        if (!entity.IsNone && world.Entities.IsAlive(entity))
        {
            recipients.Add(entity);
        }
    }

    private static void AddParty(World world, IPartyQuery? parties, EntityHandle user, List<EntityHandle> recipients)
    {
        if (user.IsNone || !world.Entities.IsAlive(user))
        {
            return;
        }

        Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];
        var count = parties?.CopyPartyMembers(world.Entities.Key(user), members) ?? 0;
        if (count == 0)
        {
            recipients.Add(user);
            return;
        }

        foreach (var entity in world.Query<Position, VitalPools>())
        {
            if (members[..count].Contains(world.Entities.Key(entity)))
            {
                recipients.Add(entity);
            }
        }
    }

    private static void AddArea(
        World world,
        MapCatalog maps,
        EntityHandle user,
        Effect effect,
        List<EntityHandle> recipients
    )
    {
        if (user.IsNone || !world.Entities.IsAlive(user) || !world.Has<Position>(user))
        {
            return;
        }

        var center = world.Read<Position>(user);
        var userIsNpc = world.Has<NpcState>(user);
        foreach (var entity in world.Query<Position, VitalPools>())
        {
            var position = world.Read<Position>(entity);
            if (
                position.Map != center.Map
                || !Floors.Meet(maps, center, position)
                || Math.Abs(position.Tile.X - center.Tile.X) > effect.AreaRadiusTiles
                || Math.Abs(position.Tile.Y - center.Tile.Y) > effect.AreaRadiusTiles
            )
            {
                continue;
            }

            // The same sides as a swing: players and creatures oppose each other.
            var enemy = entity != user && (userIsNpc ? world.Has<PlayerProfile>(entity) : world.Has<NpcState>(entity));
            var wanted = effect.Target switch
            {
                EffectTarget.AreaEnemies => enemy,
                EffectTarget.AreaAllies => !enemy,
                _ => true,
            };
            if (wanted)
            {
                recipients.Add(entity);
            }
        }
    }
}
