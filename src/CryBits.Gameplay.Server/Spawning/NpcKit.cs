using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Spawning;

/// <summary>What an NPC is given when it appears, at first or again.</summary>
internal static class NpcKit
{
    /// <summary>The rare version of a kind, when it has one that exists.</summary>
    internal static NpcDefinition? Rare(in SystemContext context, NpcDefinition kind) =>
        kind.RareVersion is { } id && context.Content.Definitions.Npcs.TryGet(id, out var rare) ? rare : null;

    private const int SlotShift = 20;

    /// <summary>Tries for a free tile in an area before settling for its centre.</summary>
    private const int TileTries = 16;

    /// <summary>An area puts nobody this close to a player.</summary>
    private const int PlayerSpaceTiles = 3;

    /// <summary>The <see cref="NpcState.SpawnIndex"/> of a helper another NPC called; it belongs to no placement.</summary>
    internal const int HelperSpawnIndex = int.MinValue;

    /// <summary>The <see cref="NpcState.SpawnIndex"/> of an NPC a map event brought; it belongs to no placement.</summary>
    internal const int EventSpawnIndex = int.MinValue + 1;

    internal static long RestUntil(in SystemContext context, BehaviorRule rule) =>
        context.Tick.Tick.Value + ((long)Math.Max(1, rule.CooldownSeconds) * context.Tick.Rate.Hertz);

    internal static int Helpers(World world, ContentId<NpcDefinition> kind, MapId map)
    {
        var count = 0;
        foreach (var handle in world.Query<NpcState, Position>())
        {
            var npc = world.Read<NpcState>(handle);
            if (
                npc.SpawnIndex == HelperSpawnIndex
                && npc.Definition == kind
                && npc.RespawnTick == 0
                && world.Read<Position>(handle).Map == map
            )
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The number <see cref="NpcState.SpawnIndex"/> holds for one NPC of a placement.</summary>
    internal static int SpawnIndex(int placement, int slot) => placement | (slot << SlotShift);

    /// <summary>The placement of a spawn index.</summary>
    internal static int PlacementOf(int spawnIndex) => spawnIndex & ((1 << SlotShift) - 1);

    /// <summary>Whether a kind is out at this time of day.</summary>
    internal static bool IsAbout(in SystemContext context, NpcDefinition definition, bool night) =>
        !context.Content.Rules.Clock.Runs
        || definition.Appears switch
        {
            NpcPresence.ByDay => !night,
            NpcPresence.ByNight => night,
            _ => true,
        };

    /// <summary>Chooses the kind a placement brings now, or nothing when none of them is out.</summary>
    internal static NpcDefinition? Choose(in SystemContext context, NpcPlacement placement, bool night, ulong salt)
    {
        NpcDefinition? only = null;
        var total = 0;
        var kinds = 0;
        for (var index = -1; index < placement.Others.Length; index++)
        {
            if (Kind(context, placement, night, index, out var weight) is { } kind)
            {
                only = kind;
                total += weight;
                kinds++;
            }
        }

        if (kinds < 2)
        {
            return only;
        }

        var roll = Random(context, salt ^ 0x6B696E64UL).NextInt32(total);
        for (var index = -1; index < placement.Others.Length; index++)
        {
            if (Kind(context, placement, night, index, out var weight) is { } kind && (roll -= weight) < 0)
            {
                return kind;
            }
        }

        return only;
    }

    // Index -1 is the placement's own NPC.
    private static NpcDefinition? Kind(
        in SystemContext context,
        NpcPlacement placement,
        bool night,
        int index,
        out int weight
    )
    {
        var id = index < 0 ? placement.Npc : placement.Others[index].Npc;
        weight = Math.Max(index < 0 ? placement.Weight : placement.Others[index].Weight, 1);
        return context.Content.Definitions.Npcs.TryGet(id, out var kind) && IsAbout(context, kind, night) ? kind : null;
    }

    /// <summary>
    /// A free tile of the area a placement fills, or <see langword="null"/> to wait while every one tried is taken
    /// or beside a player.
    /// </summary>
    internal static TilePosition? AreaTile(
        in SystemContext context,
        MapCatalogCollision collision,
        MapId map,
        NpcPlacement placement,
        EntityHandle self,
        ulong salt
    )
    {
        var random = Random(context, salt ^ 0x74696C65UL);
        var radius = Math.Min(placement.Radius, NpcPlacement.MaxRadius);
        for (var attempt = 0; attempt < TileTries && radius > 0; attempt++)
        {
            var tile = new TilePosition(
                placement.Position.X + random.NextInt32((2 * radius) + 1) - radius,
                placement.Position.Y + random.NextInt32((2 * radius) + 1) - radius
            );
            if (!collision.IsBlocked(map, tile, self) && !NearPlayer(context.World, map, tile))
            {
                return tile;
            }
        }

        // A single authored spot is used as it is; an area never drops anyone beside a player.
        return radius > 0 && NearPlayer(context.World, map, placement.Position) ? null : placement.Position;
    }

    private static bool NearPlayer(World world, MapId map, TilePosition tile)
    {
        foreach (var player in world.Query<PlayerProfile, Position>())
        {
            var position = world.Read<Position>(player);
            if (
                position.Map == map
                && Math.Abs(position.Tile.X - tile.X) <= PlayerSpaceTiles
                && Math.Abs(position.Tile.Y - tile.Y) <= PlayerSpaceTiles
            )
            {
                return true;
            }
        }

        return false;
    }

    private static DeterministicRandom Random(in SystemContext context, ulong salt) =>
        DeterministicRandom.Create(context.Random.Seed(context.Tick.Tick, RandomStream.Spawn) ^ salt).Fork(salt);

    /// <summary>Chooses which version appears.</summary>
    internal static NpcDefinition Pick(in SystemContext context, NpcDefinition kind, ulong salt)
    {
        if (kind.RareChancePerMille <= 0 || Rare(context, kind) is not { } rare)
        {
            return kind;
        }

        var random = DeterministicRandom
            .Create(context.Random.Seed(context.Tick.Tick, RandomStream.Ai) ^ 0x72617265UL)
            .Fork(salt);
        return random.NextBool(Math.Min(kind.RareChancePerMille, 1000), 1000) ? rare : kind;
    }

    /// <summary>Whether a version needs the parts for casting or shooting.</summary>
    internal static bool Casts(NpcDefinition definition) =>
        !definition.Spells.IsDefaultOrEmpty
        || definition.Rules.Any(static rule => rule.Spell is not null)
        || definition.Weapon?.Shape == WeaponShape.Projectile;

    /// <summary>Whether anything a placement may bring needs those parts.</summary>
    internal static bool AnyCasts(in SystemContext context, NpcPlacement placement)
    {
        for (var index = -1; index < placement.Others.Length; index++)
        {
            var id = index < 0 ? placement.Npc : placement.Others[index].Npc;
            if (
                context.Content.Definitions.Npcs.TryGet(id, out var kind)
                && (Casts(kind) || (Rare(context, kind) is { } rare && Casts(rare)))
            )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The spells a version knows: its list and those its rules cast.</summary>
    internal static Spellbook Book(NpcDefinition definition)
    {
        var book = Spellbook.Empty;
        foreach (var spell in definition.Spells)
        {
            _ = book.TryLearn(spell, out book);
        }

        foreach (var rule in definition.Rules)
        {
            if (rule.Spell is { } spell)
            {
                _ = book.TryLearn(spell, out book);
            }
        }

        return book;
    }
}
