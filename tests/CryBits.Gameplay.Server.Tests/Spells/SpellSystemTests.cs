using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Tests.Spells;

/// <summary>Covers casting, its costs and refusals, areas, projectiles and dashing.</summary>
public sealed class SpellSystemTests
{
    private static SpellDefinition Spell(int number, string key) =>
        new()
        {
            Id = new ContentId<SpellDefinition>(Guid.Parse($"22222222-2222-4222-8222-{number:D12}")),
            Name = new LocalizationKey("spell." + key),
            Key = key,
            RangeTiles = 5,
            Effects = [new DamageEffect(7)],
        };

    private static readonly SpellDefinition Bolt = Spell(1, "bolt") with { ManaCost = 10, CooldownTicks = 60 };
    private static readonly SpellDefinition Slow = Spell(2, "slow") with { CastTicks = 10, ManaCost = 10 };
    private static readonly SpellDefinition Whirl = Spell(3, "whirl") with { RangeTiles = 0, RadiusTiles = 1 };
    private static readonly SpellDefinition Arrow = Spell(4, "arrow") with
    {
        Target = SpellTarget.Direction,
        RangeTiles = 8,
        ProjectileSpeed = WorldUnits.PerTile * 3,
    };

    private static readonly SpellDefinition Dart = Arrow with
    {
        Id = new ContentId<SpellDefinition>(Guid.Parse("22222222-2222-4222-8222-000000000007")),
        Name = new LocalizationKey("spell.dart"),
        Key = "dart",
        RangeTiles = 3,
    };

    private static readonly SpellDefinition Dash = Spell(5, "dash") with
    {
        Target = SpellTarget.Self,
        Effects = [],
        CasterEffects = [new DashEffect(3)],
    };

    private static readonly SpellDefinition Mend = Spell(6, "mend") with
    {
        Target = SpellTarget.Ally,
        Effects = [new HealEffect(20)],
    };

    private static readonly ContentId<VisualEffectDefinition> Boom = new(
        Guid.Parse("7e000000-0000-4000-8000-000000000001")
    );

    private sealed class Field
    {
        internal Field(
            Func<TilePosition, bool>? blocked = null,
            bool duel = true,
            ImmutableArray<WarpEdge> warps = default,
            Func<ContentSnapshot, ContentSnapshot>? change = null
        )
        {
            var rules = GameRules.Default with
            {
                FairPlay = new FairPlayRules { PlayersCanFight = duel, ProtectionSeconds = 0 },
            };
            var content = CoreSystemTestKit.NewContent(rules, blocked: blocked, includeWarpMap: true, warps: warps);
            content = change?.Invoke(content) ?? content;
            content = content.WithDefinitions(
                content.Definitions with
                {
                    Spells = new DefinitionCatalog<SpellDefinition>([
                        .. new[] { Bolt, Slow, Whirl, Arrow, Dash, Mend, Dart }.Select(spell =>
                            spell with
                            {
                                ImpactVisual = Boom,
                            }
                        ),
                    ]),
                }
            );
            Zone = CoreSystemTestKit.NewZone(content, withSystems: false);
        }

        internal CoreZone Zone { get; }

        internal World World => Zone.World;

        internal EntityHandle Caster(int key, int x, int y, int mp = 50)
        {
            var player = CoreSystemTestKit.AddPlayer(Zone, key, new TilePosition(x, y), mp: mp);
            return Teach(player);
        }

        internal EntityHandle Teach(EntityHandle entity)
        {
            var book = Spellbook.Empty;
            foreach (var spell in new[] { Bolt, Slow, Whirl, Arrow, Dash, Mend, Dart })
            {
                Assert.True(book.TryLearn(spell.Id, out book));
            }

            World.Add(entity, book);
            World.Add(entity, Casting.Empty);
            return entity;
        }

        internal void Cast(EntityHandle caster, SpellDefinition spell, EntityHandle target, long tick)
        {
            Zone.AddCommand(new PlayerCommand<CastSpell>(caster, 1, new CastSpell(spell.Id, target)));
            Run(tick);
        }

        internal void Run(long tick)
        {
            Zone.Boundary.Events.BeginPhase();
            var context = Zone.Context(tick);
            new ProjectileSystem().Execute(context);
            new SpellSystem().Execute(context);
            new EffectSystem().Execute(context);
            Zone.Boundary.Commands.Clear();
            Zone.Boundary.Events.EndPhase();
            Cues.AddRange(Zone.Events<VisualCueEvent>().ToArray());
        }

        internal void Walk(EntityHandle entity, long tick)
        {
            Zone.AddCommand(new MoveCommand(entity, (uint)tick, Heading.Down.Value, MovementMode.Walk));
            Zone.Boundary.Events.BeginPhase();
            new Server.Movement.MovementSystem().Execute(Zone.Context(tick));
            Zone.Boundary.Commands.Clear();
            Zone.Boundary.Events.EndPhase();
        }

        internal List<VisualCueEvent> Cues { get; } = [];

        internal int Hp(EntityHandle entity) => World.Read<VitalPools>(entity).Hp;

        internal int Mp(EntityHandle entity) => World.Read<VitalPools>(entity).Mp;
    }

    [Fact]
    public void A_cast_takes_mana_hurts_and_waits_out_its_cooldown()
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 4);

        field.Cast(alice, Bolt, bruna, 1000);
        field.Cast(alice, Bolt, bruna, 1001);

        Assert.Equal((93, 40), (field.Hp(bruna), field.Mp(alice)));

        field.Cast(alice, Bolt, bruna, 1060);
        Assert.Equal((86, 30), (field.Hp(bruna), field.Mp(alice)));
    }

    [Fact]
    public void A_hit_shows_on_the_one_hit_and_a_burst_once_in_its_middle()
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 3);
        _ = field.Caster(3, 3, 2);

        field.Cast(alice, Bolt, bruna, 1000);
        var single = Assert.Single(field.Cues);
        Assert.Equal((bruna, Boom), (single.Entity, single.Visual));

        field.Cast(alice, Whirl, EntityHandle.None, 1001);
        var center = Assert.Single(field.Cues.Skip(1));
        Assert.Equal((EntityHandle.None, alice), (center.Entity, center.Source));
        Assert.Equal(field.World.Read<Position>(alice).World, center.At);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_shot_shows_where_it_ends_against_a_wall_or_at_its_range(bool wall)
    {
        var field = new Field(wall ? tile => tile == new TilePosition(5, 2) : null);
        var alice = field.Caster(1, 2, 2);
        using (var write = field.World.Write<Position>(alice))
        {
            write.Value = write.Value with { Facing = Direction.Right };
        }

        field.Cast(alice, wall ? Arrow : Dart, EntityHandle.None, 1000);
        for (var tick = 1001; tick < 1010; tick++)
        {
            field.Run(tick);
        }

        var cue = Assert.Single(field.Cues);
        var start = field.World.Read<Position>(alice).World;
        Assert.True(cue.Entity.IsNone);
        Assert.Equal(start.Y, cue.At.Y);
        Assert.InRange(cue.At.X - start.X, wall ? 1 : 3 * WorldUnits.PerTile, 3 * WorldUnits.PerTile);
    }

    [Fact]
    public void A_refused_cast_costs_nothing()
    {
        var field = new Field(duel: false);
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 4);
        var poor = field.Caster(3, 3, 3, mp: 5);

        field.Cast(alice, Bolt, bruna, 1000);
        field.Cast(poor, Bolt, EntityHandle.None, 1001);

        Assert.Equal((100, 50, 5), (field.Hp(bruna), field.Mp(alice), field.Mp(poor)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cast_time_ends_in_the_spell_unless_the_caster_walks(bool walks)
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 4);

        field.Cast(alice, Slow, bruna, 1000);
        Assert.Equal((100, 50), (field.Hp(bruna), field.Mp(alice)));
        if (walks)
        {
            var moved = field.World.Read<Position>(alice) with { World = new TilePosition(3, 2).ToWorldCenter() };
            using var write = field.World.Write<Position>(alice);
            write.Value = moved;
        }

        field.Run(1010);

        Assert.Equal(walks ? (100, 50) : (93, 40), (field.Hp(bruna), field.Mp(alice)));
        Assert.False(field.World.Read<Casting>(alice).IsCasting);
    }

    [Fact]
    public void A_spell_without_range_hits_everyone_around_the_caster_once()
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 2);
        var near = field.Caster(2, 3, 2);
        var other = field.Caster(3, 2, 3);
        var far = field.Caster(4, 6, 6);

        field.Cast(alice, Whirl, EntityHandle.None, 1000);

        Assert.Equal((100, 93, 93, 100), (field.Hp(alice), field.Hp(near), field.Hp(other), field.Hp(far)));
    }

    [Theory]
    [InlineData(false, 93)]
    [InlineData(true, 100)]
    public void A_fast_projectile_hits_what_is_in_the_way_and_never_passes_a_wall(bool wall, int hp)
    {
        var field = new Field(blocked: tile => wall && tile.Y == 4);
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 6);

        field.Cast(alice, Arrow, EntityHandle.None, 1000);
        Assert.Equal(100, field.Hp(bruna));
        for (var tick = 1001; tick < 1006; tick++)
        {
            field.Run(tick);
        }

        Assert.Equal(hp, field.Hp(bruna));
        Assert.All(field.World.Read<Casting>(alice).Projectiles.ToArray(), shot => Assert.True(shot.IsEmpty));
    }

    [Fact]
    public void A_projectile_does_not_follow_its_caster_to_another_map()
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 6);
        field.Cast(alice, Arrow, EntityHandle.None, 1000);
        foreach (var entity in new[] { alice, bruna })
        {
            using var write = field.World.Write<Position>(entity);
            write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
        }

        for (var tick = 1001; tick < 1006; tick++)
        {
            field.Run(tick);
        }

        Assert.Equal(100, field.Hp(bruna));
        Assert.All(field.World.Read<Casting>(alice).Projectiles.ToArray(), shot => Assert.True(shot.IsEmpty));
    }

    [Fact]
    public void A_dash_stops_before_a_wall()
    {
        var field = new Field(blocked: tile => tile.Y == 4);
        var alice = field.Caster(1, 2, 1);

        field.Cast(alice, Dash, EntityHandle.None, 1000);

        Assert.Equal(new TilePosition(2, 3), field.World.Read<Position>(alice).Tile);
    }

    [Fact]
    public void A_dash_from_between_tiles_stops_at_a_wall_and_walking_does_not_pass_it()
    {
        var field = new Field(blocked: tile => tile.Y == 5);
        var alice = field.Caster(1, 2, 1);
        using (var write = field.World.Write<Position>(alice))
        {
            write.Value = write.Value with { World = write.Value.World with { Y = 1924 } };
        }

        field.Cast(alice, Dash, EntityHandle.None, 1000);
        for (var tick = 1001; tick < 1041; tick++)
        {
            field.Walk(alice, tick);
        }

        var feet = field.World.Read<Position>(alice).World.Y + CharacterBody.Box.HalfHeight;
        Assert.Equal(5 * WorldUnits.PerTile, feet);
    }

    [Fact]
    public void A_dash_stops_at_an_event_the_player_sees_as_solid()
    {
        var gate = new ContentId<EventDefinition>(Guid.Parse("e7e70000-0000-4000-8000-0000000000aa"));
        var field = new Field(change: content => WithEvent(content, gate, new TilePosition(2, 3)));
        var alice = field.Caster(1, 2, 1);
        field.World.Add(alice, EventViews.Create(CoreSystemTestKit.Map, default, [new EventView(0, 0)]));

        field.Cast(alice, Dash, EntityHandle.None, 1000);

        Assert.Equal(new TilePosition(2, 2), field.World.Read<Position>(alice).Tile);
    }

    [Fact]
    public void A_dash_takes_the_warp_it_crosses()
    {
        var door = new TilePosition(2, 3);
        var field = new Field(
            warps:
            [
                new WarpEdge(door, new WarpTarget(CoreSystemTestKit.WarpMap, new TilePosition(5, 5), Direction.Down)),
            ]
        );
        var alice = field.Caster(1, 2, 1);

        field.Cast(alice, Dash, EntityHandle.None, 1000);

        var at = field.World.Read<Position>(alice);
        Assert.Equal((CoreSystemTestKit.WarpMap, new TilePosition(5, 5)), (at.Map, at.Tile));
    }

    [Fact]
    public void A_stunned_player_cannot_dash()
    {
        var stun = new StatusDefinition
        {
            Id = new ContentId<StatusDefinition>(Guid.Parse("57000000-0000-4000-8000-0000000000aa")),
            Name = new LocalizationKey("status.stun"),
            Key = "stun",
            Restrictions = StatusRestriction.CannotMove,
            DurationTicks = 100,
        };
        var field = new Field(change: content =>
            content.WithDefinitions(
                content.Definitions with
                {
                    Statuses = new DefinitionCatalog<StatusDefinition>([stun]),
                }
            )
        );
        var alice = field.Caster(1, 2, 1);
        field.World.Add(alice, ActiveStatuses.Empty.WithSlot(0, new StatusInstance(stun.Id, default, 0, 0, 0, 1)));

        field.Cast(alice, Dash, EntityHandle.None, 1000);

        Assert.Equal(new TilePosition(2, 1), field.World.Read<Position>(alice).Tile);
    }

    private static ContentSnapshot WithEvent(ContentSnapshot content, ContentId<EventDefinition> id, TilePosition tile)
    {
        var events = new DefinitionCatalog<EventDefinition>([
            new EventDefinition
            {
                Id = id,
                Name = new LocalizationKey("event.gate"),
                Pages = [new EventPage { Blocks = true }],
            },
        ]);
        var maps = content.Maps.Items.Select(map =>
            map.Definition.Id != CoreSystemTestKit.Map
                ? map
                : new MapContent(
                    map.Definition with
                    {
                        Events = [new EventPlacement(Guid.Parse("e7e70000-0000-4000-8000-0000000000ab"), id, tile)],
                    },
                    map.Chunks
                )
        );
        return new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions with
            {
                Events = events,
            },
            new MapCatalog([.. maps]),
            content.Assets,
            content.Rules,
            content.Localization
        );
    }

    [Fact]
    public void A_character_who_dashed_can_walk_on()
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 1);
        field.Cast(alice, Dash, EntityHandle.None, 1000);
        field.Zone.Spatial.Validate(field.World);

        // Walking far enough to leave the tile moves the index from where the dash landed.
        for (var tick = 1001; tick < 1021; tick++)
        {
            field.Walk(alice, tick);
        }

        Assert.True(field.World.Read<Position>(alice).Tile.Y > 4);
        field.Zone.Spatial.Validate(field.World);
    }

    [Fact]
    public void A_heal_restores_the_chosen_player()
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 3);
        using (var write = field.World.Write<VitalPools>(bruna))
        {
            write.Value = write.Value with { Hp = 50 };
        }

        field.Cast(alice, Mend, bruna, 1000);

        Assert.Equal(70, field.Hp(bruna));
    }

    [Fact]
    public void A_heal_with_an_enemy_selected_lands_on_the_caster()
    {
        var field = new Field();
        var alice = field.Caster(1, 2, 2);
        var bruna = field.Caster(2, 2, 3);
        using (var write = field.World.Write<VitalPools>(alice))
        {
            write.Value = write.Value with { Hp = 50 };
        }

        // An entity that is no character at all stands in for anything the spell cannot help.
        field.World.Remove<PlayerProfile>(bruna);
        field.Cast(alice, Mend, bruna, 1000);

        Assert.Equal(70, field.Hp(alice));
    }
}
