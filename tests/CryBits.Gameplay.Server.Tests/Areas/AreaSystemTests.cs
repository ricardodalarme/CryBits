using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Game;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Areas;

/// <summary>Covers persistent ground areas: warning, pulses, shapes, movement, following and combat rules.</summary>
public sealed class AreaSystemTests
{
    private static readonly AreaDefinition WarningCircle = Area(1, area =>
        area with
        {
            Shape = AreaShape.Circle,
            RadiusTiles = 1,
            WarningTicks = 5,
            Pulses = 1,
            PulseIntervalTicks = 10,
            StayEffects = [new DamageEffect(10)],
        }
    );

    /// <summary>A circular area waits out its warning, hits once, and then leaves nothing behind.</summary>
    [Fact]
    public void Warning_delays_the_first_pulse_and_one_pulse_cleans_up()
    {
        var field = new Field(WarningCircle);
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        Assert.Equal(100, field.Hp(target));
        Assert.Equal(1, field.AreaCount);

        for (var tick = 101; tick <= 104; tick++)
        {
            field.Run(tick);
            Assert.Equal(100, field.Hp(target));
        }

        field.Run(105);
        Assert.Equal(90, field.Hp(target));
        Assert.Equal(0, field.AreaCount);
    }

    /// <summary>Several pulses run at their interval and stop after the last one.</summary>
    [Fact]
    public void Pulses_run_at_their_interval_and_stop_after_the_last_one()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 1,
                    WarningTicks = 2,
                    Pulses = 3,
                    PulseIntervalTicks = 5,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        Assert.Equal(100, field.Hp(target));
        field.Run(101);
        Assert.Equal(100, field.Hp(target));
        field.Run(102);
        Assert.Equal(90, field.Hp(target));
        field.Run(106);
        Assert.Equal(90, field.Hp(target));
        field.Run(107);
        Assert.Equal(80, field.Hp(target));
        field.Run(111);
        Assert.Equal(80, field.Hp(target));
        field.Run(112);
        Assert.Equal(70, field.Hp(target));
        Assert.Equal(0, field.AreaCount);

        field.Run(120);
        Assert.Equal(70, field.Hp(target));
    }

    /// <summary>Enter, stay and leave effects fire at the right transitions.</summary>
    [Fact]
    public void Enter_stay_and_leave_effects_fire_once_per_transition()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 1,
                    WarningTicks = 0,
                    Pulses = 5,
                    PulseIntervalTicks = 10,
                    EnterEffects = [new DamageEffect(1)],
                    StayEffects = [new DamageEffect(2)],
                    LeaveEffects = [new DamageEffect(3)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 6, 6, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        Assert.Equal(100, field.Hp(target));

        Move(field, target, new TilePosition(3, 2));
        field.Run(101);
        Assert.Equal(99, field.Hp(target));

        field.Run(102);
        Assert.Equal(99, field.Hp(target));

        field.Run(110);
        Assert.Equal(97, field.Hp(target));

        Move(field, target, new TilePosition(6, 6));
        field.Run(111);
        Assert.Equal(94, field.Hp(target));

        field.Run(112);
        Assert.Equal(94, field.Hp(target));
    }

    /// <summary>A following area lands on the caster's new place, not the old one.</summary>
    [Fact]
    public void A_following_area_moves_with_its_caster()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 1,
                    WarningTicks = 5,
                    Pulses = 1,
                    PulseIntervalTicks = 10,
                    FollowCaster = true,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var nearNew = field.Npc(2, 3, 3, hp: 100);
        var nearOld = field.Npc(3, 3, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        Move(field, caster, new TilePosition(2, 2));
        Move(field, nearNew, new TilePosition(3, 2));
        field.Run(101);

        Move(field, caster, new TilePosition(4, 4));
        Move(field, nearNew, new TilePosition(5, 4));
        field.Run(105);

        Assert.Equal(90, field.Hp(nearNew));
        Assert.Equal(100, field.Hp(nearOld));
    }

    /// <summary>Growing after a pulse makes the next pulse reach farther.</summary>
    [Fact]
    public void An_area_grows_after_a_pulse()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 1,
                    WarningTicks = 0,
                    Pulses = 2,
                    PulseIntervalTicks = 5,
                    GrowPerPulseTiles = 1,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 3, 3);
        var far = field.Npc(2, 5, 3, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        Assert.Equal(100, field.Hp(far));

        field.Run(105);
        Assert.Equal(90, field.Hp(far));
    }

    /// <summary>Moving after a pulse carries the next pulse one tile along the facing.</summary>
    [Fact]
    public void An_area_moves_after_a_pulse()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 1,
                    WarningTicks = 0,
                    Pulses = 2,
                    PulseIntervalTicks = 5,
                    MovePerPulseTiles = 1,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        using (var write = field.World.Write<Position>(caster))
        {
            write.Value = write.Value with { Facing = Direction.Right };
        }

        var far = field.Npc(2, 4, 2, hp: 100);
        field.Cast(caster, 0, EntityHandle.None, 100);
        Assert.Equal(100, field.Hp(far));

        field.Run(105);
        Assert.Equal(90, field.Hp(far));
    }

    /// <summary>A moving area on a raised floor still stops at walls and the map edge.</summary>
    [Fact]
    public void A_raised_floor_area_cannot_move_through_walls_or_leave_the_map()
    {
        var mover = Area(1, area =>
            area with
            {
                Shape = AreaShape.Circle,
                RadiusTiles = 1,
                WarningTicks = 0,
                Pulses = 2,
                PulseIntervalTicks = 10,
                MovePerPulseTiles = 1,
                StayEffects = [new DamageEffect(1)],
            }
        );
        var walled = new Field(mover, blocked: tile => tile == new TilePosition(3, 2));
        var caster = walled.Caster(1, 2, 2);
        using (var write = walled.World.Write<Position>(caster))
        {
            write.Value = write.Value with { Facing = Direction.Right, Floor = Floors.Raised };
        }

        walled.Cast(caster, 0, EntityHandle.None, 100);
        Assert.Equal(new TilePosition(2, 2), walled.AreaTile());

        var edge = new Field(mover);
        var edgeCaster = edge.Caster(2, 7, 2);
        using (var write = edge.World.Write<Position>(edgeCaster))
        {
            write.Value = write.Value with { Facing = Direction.Right, Floor = Floors.Raised };
        }

        edge.Cast(edgeCaster, 0, EntityHandle.None, 100);
        Assert.Equal(new TilePosition(7, 2), edge.AreaTile());
    }

    /// <summary>A line area hits the row straight ahead and not the side.</summary>
    [Fact]
    public void A_line_area_reaches_straight_ahead_only()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Line,
                    LengthTiles = 3,
                    WidthTiles = 1,
                    WarningTicks = 0,
                    Pulses = 1,
                    PulseIntervalTicks = 10,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        using (var write = field.World.Write<Position>(caster))
        {
            write.Value = write.Value with { Facing = Direction.Right };
        }

        var ahead = field.Npc(2, 4, 2, hp: 100);
        var side = field.Npc(3, 2, 4, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);

        Assert.Equal(90, field.Hp(ahead));
        Assert.Equal(100, field.Hp(side));
    }

    /// <summary>A cone area hits ahead inside its angle and not behind.</summary>
    [Fact]
    public void A_cone_area_reaches_ahead_and_not_behind()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Cone,
                    LengthTiles = 3,
                    WarningTicks = 0,
                    Pulses = 1,
                    PulseIntervalTicks = 10,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        using (var write = field.World.Write<Position>(caster))
        {
            write.Value = write.Value with { Facing = Direction.Right };
        }

        var ahead = field.Npc(2, 4, 2, hp: 100);
        var behind = field.Npc(3, 0, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);

        Assert.Equal(90, field.Hp(ahead));
        Assert.Equal(100, field.Hp(behind));
    }

    /// <summary>A rectangle area covers its box and not a corner outside it.</summary>
    [Fact]
    public void A_rectangle_area_covers_its_box_only()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Rectangle,
                    WidthTiles = 3,
                    HeightTiles = 2,
                    WarningTicks = 0,
                    Pulses = 1,
                    PulseIntervalTicks = 10,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 3, 3);
        var inside = field.Npc(2, 4, 3, hp: 100);
        var beside = field.Npc(3, 3, 6, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);

        Assert.Equal(90, field.Hp(inside));
        Assert.Equal(100, field.Hp(beside));
    }

    /// <summary>A safe area protects a player from another player's area.</summary>
    [Fact]
    public void A_safe_area_stops_an_enemy_area_from_hurting_a_player()
    {
        var field = new Field(null, [WarningCircle], MapFightRule.Safe);
        var caster = field.Caster(1, 2, 2);
        var victim = field.Player(2, 3, 2);

        field.Cast(caster, 0, EntityHandle.None, 100);
        field.Run(105);

        Assert.Equal(100, field.Hp(victim));
    }

    /// <summary>An area that follows a dead, departed or disconnected caster removes itself.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_area_removes_itself_when_its_caster_dies_or_leaves_the_map(bool dies)
    {
        var field = new Field(WarningCircle);
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        if (dies)
        {
            using var write = field.World.Write<VitalPools>(caster);
            write.Value = new VitalPools(0, 0, 100, 50);
        }
        else
        {
            using var write = field.World.Write<Position>(caster);
            write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
        }

        field.Run(101);
        field.Run(105);

        Assert.Equal(0, field.AreaCount);
        Assert.Equal(100, field.Hp(target));
    }

    /// <summary>Party members are not hurt by an enemy area.</summary>
    [Fact]
    public void Party_members_are_not_hurt_by_an_enemy_area()
    {
        var field = new Field(WarningCircle);
        var caster = field.Caster(1, 2, 2);
        var ally = field.Player(2, 3, 2);
        var parties = field.Parties;
        var casterKey = field.World.Entities.Key(caster);
        var allyKey = field.World.Entities.Key(ally);
        Assert.True(parties.TryInvite(new Core.Time.Tick(1), casterKey, allyKey, out _));
        Assert.True(parties.TryAccept(new Core.Time.Tick(2), casterKey, allyKey, out _));

        field.Cast(caster, 0, EntityHandle.None, 100);
        field.Run(105);

        Assert.Equal(100, field.Hp(ally));
    }

    /// <summary>The same pulses and damage repeat for a fixed seed.</summary>
    [Fact]
    public void Area_pulses_repeat_for_the_same_seed()
    {
        static int[] Run()
        {
            var field = new Field(
                Area(1, area =>
                    area with
                    {
                        Shape = AreaShape.Circle,
                        RadiusTiles = 2,
                        WarningTicks = 3,
                        Pulses = 3,
                        PulseIntervalTicks = 4,
                        StayEffects = [new DamageEffect(10)],
                    }
                )
            );
            var caster = field.Caster(1, 3, 3);
            var first = field.Npc(2, 4, 3, hp: 100);
            var second = field.Npc(3, 3, 4, hp: 100);
            field.Cast(caster, 0, EntityHandle.None, 100);
            for (var tick = 101; tick <= 115; tick++)
            {
                field.Run(tick);
            }

            return [field.Hp(first), field.Hp(second)];
        }

        var once = Run();
        Assert.Equal([70, 70], once);
        Assert.Equal(once, Run());
    }

    /// <summary>A one-pulse area removed during its own tick leaves no dead contact or rejected command.</summary>
    [Fact]
    public void A_one_pulse_area_clears_its_contact_at_the_phase_boundary()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 1,
                    WarningTicks = 0,
                    Pulses = 1,
                    PulseIntervalTicks = 10,
                    StayEffects = [new DamageEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);

        Assert.Equal(0, field.AreaCount);
        Assert.Equal(90, field.Hp(target));
        Assert.True(field.Zone.Boundary.Structural.Rejections.IsEmpty);
        if (field.World.Has<AreaContact>(target))
        {
            Assert.True(field.World.Read<AreaContact>(target).IsEmpty);
        }
    }

    /// <summary>An allies area heals its caster and party members, not strangers or enemies.</summary>
    [Fact]
    public void An_allies_area_reaches_the_caster_and_party_only()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 1,
                    PulseIntervalTicks = 10,
                    Targets = AreaTargets.Allies,
                    StayEffects = [new HealEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 3, 3);
        var ally = field.Player(2, 4, 3);
        var stranger = field.Player(3, 4, 4);
        var enemy = field.Npc(4, 3, 4, hp: 100);
        SetVitals(field, caster, 50, 100);
        SetVitals(field, ally, 50, 100);
        SetVitals(field, stranger, 50, 100);
        SetVitals(field, enemy, 50, 100);
        Assert.True(
            field.Parties.TryInvite(
                new Core.Time.Tick(1),
                field.World.Entities.Key(caster),
                field.World.Entities.Key(ally),
                out _
            )
        );
        Assert.True(
            field.Parties.TryAccept(
                new Core.Time.Tick(2),
                field.World.Entities.Key(caster),
                field.World.Entities.Key(ally),
                out _
            )
        );

        field.Cast(caster, 0, EntityHandle.None, 100);

        Assert.Equal(60, field.Hp(caster));
        Assert.Equal(60, field.Hp(ally));
        Assert.Equal(50, field.Hp(stranger));
        Assert.Equal(50, field.Hp(enemy));
    }

    /// <summary>An everyone area reaches the caster, strangers and enemies inside alike.</summary>
    [Fact]
    public void An_everyone_area_reaches_every_living_character_inside()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 1,
                    PulseIntervalTicks = 10,
                    Targets = AreaTargets.Everyone,
                    StayEffects = [new HealEffect(10)],
                }
            )
        );
        var caster = field.Caster(1, 3, 3);
        var stranger = field.Player(2, 4, 4);
        var enemy = field.Npc(3, 3, 4, hp: 100);
        SetVitals(field, caster, 50, 100);
        SetVitals(field, stranger, 50, 100);
        SetVitals(field, enemy, 50, 100);

        field.Cast(caster, 0, EntityHandle.None, 100);

        Assert.Equal(60, field.Hp(caster));
        Assert.Equal(60, field.Hp(stranger));
        Assert.Equal(60, field.Hp(enemy));
    }

    /// <summary>Two fixed-seed runs with moving, growing areas hash identical mid-run state.</summary>
    [Fact]
    public void Area_mid_run_state_hash_repeats_for_the_same_seed()
    {
        static (ulong Hash, int First, int Second, int Contacts) Run()
        {
            var field = new Field(
                Area(1, area =>
                    area with
                    {
                        Shape = AreaShape.Circle,
                        RadiusTiles = 1,
                        WarningTicks = 2,
                        Pulses = 5,
                        PulseIntervalTicks = 3,
                        GrowPerPulseTiles = 1,
                        MovePerPulseTiles = 1,
                        StayEffects = [new DamageEffect(10)],
                    }
                )
            );
            var caster = field.Caster(1, 3, 3);
            using (var write = field.World.Write<Position>(caster))
            {
                write.Value = write.Value with { Facing = Direction.Right };
            }

            var first = field.Npc(2, 4, 3, hp: 100);
            var second = field.Npc(3, 3, 4, hp: 100);
            field.Cast(caster, 0, EntityHandle.None, 100);
            for (var tick = 101; tick <= 108; tick++)
            {
                field.Run(tick);
            }

            var contacts = 0;
            foreach (var entity in field.World.Query<AreaContact>())
            {
                contacts += field.World.Read<AreaContact>(entity).Count;
            }

            return (ZoneStateHash.Compute(field.World), field.Hp(first), field.Hp(second), contacts);
        }

        var once = Run();
        var twice = Run();

        Assert.Equal(once, twice);
        Assert.True(once.Contacts > 0);
        Assert.NotEqual(0UL, once.Hash);
    }

    /// <summary>An area publishes the public shape, source and timing that clients draw.</summary>
    [Fact]
    public void An_area_publishes_its_public_view()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 5,
                    Pulses = 3,
                    PulseIntervalTicks = 10,
                    StayEffects = [new DamageEffect(1)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);

        field.Cast(caster, 0, EntityHandle.None, 100);

        var area = field.AreaHandle();
        var view = field.World.Read<AreaView>(area);
        Assert.Equal(AreaShape.Circle, view.Shape);
        Assert.Equal(2, view.RadiusTiles);
        Assert.Equal(100, view.StartTick);
        Assert.Equal(105, view.WarningUntilTick);
        Assert.Equal(10, view.PulseIntervalTicks);
        Assert.Equal(3, view.PulsesLeft);
        Assert.Equal(AreaTargets.Enemies, view.Targets);
    }

    /// <summary>An area emits public spawn and effect facts for modules and scripts.</summary>
    [Fact]
    public void Area_emits_public_spawn_and_effect_events()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 1,
                    WarningTicks = 0,
                    Pulses = 2,
                    PulseIntervalTicks = 10,
                    StayEffects = [new DamageEffect(1)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);

        var spawned = field.Zone.Events<AreaSpawnedEvent>().ToArray();
        var spawnedEvent = Assert.Single(spawned);
        Assert.Equal(field.AreaHandle(), spawnedEvent.Area);
        Assert.Equal(caster, spawnedEvent.Source);
        var effects = field.Zone.Events<AreaEffectEvent>().ToArray();
        Assert.Contains(effects, effect =>
            effect.Phase == AreaEffectPhase.Stayed
            && effect.Area == spawnedEvent.Area
            && effect.Target == target
            && effect.Source == caster
        );
    }

    /// <summary>More overlapping areas than the old contact limit still apply their effects.</summary>
    [Fact]
    public void Many_overlapping_areas_all_reach_the_target()
    {
        var areas = new AreaDefinition[20];
        for (var index = 0; index < areas.Length; index++)
        {
            areas[index] = Area(index + 1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 2,
                    PulseIntervalTicks = 10,
                    EnterEffects = [new DamageEffect(1)],
                }
            );
        }

        var field = new Field(null, areas);
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);

        field.CastAll(caster, 100);

        Assert.Equal(80, field.Hp(target));
        Assert.Equal(20, field.AreaCount);
        Assert.Equal(20, field.World.Read<AreaContact>(target).Count);
    }

    /// <summary>Safe leaving effects still fire when the area is removed because its source died.</summary>
    [Fact]
    public void Leave_effects_still_fire_when_the_source_dies()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 5,
                    PulseIntervalTicks = 10,
                    LeaveEffects = [new HealEffect(3)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);
        SetVitals(field, target, 50, 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        Assert.Equal(1, field.World.Read<AreaContact>(target).Count);
        using (var write = field.World.Write<VitalPools>(caster))
        {
            write.Value = new VitalPools(0, 0, 100, 50);
        }

        field.Run(101);

        Assert.Equal(0, field.AreaCount);
        Assert.Contains(field.Zone.Events<AreaEffectEvent>().ToArray(), effect => effect.Phase == AreaEffectPhase.Left);
        Assert.NotEmpty(field.Zone.Events<Shared.Effects.EffectAppliedEvent>().ToArray());
        Assert.Equal(53, field.Hp(target));
    }

    /// <summary>Hostile leaving effects are refused when the area no longer has a live source on its map.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Hostile_leave_effects_need_a_live_source(bool leavesMap)
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 5,
                    PulseIntervalTicks = 10,
                    LeaveEffects = [new DamageEffect(3)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Npc(2, 3, 2, hp: 100);

        field.Cast(caster, 0, EntityHandle.None, 100);
        if (leavesMap)
        {
            using var write = field.World.Write<Position>(caster);
            write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
        }
        else
        {
            using var write = field.World.Write<VitalPools>(caster);
            write.Value = new VitalPools(0, 0, 100, 50);
        }

        field.Run(101);

        Assert.Equal(0, field.AreaCount);
        Assert.Equal(100, field.Hp(target));
    }

    /// <summary>Friendly area keys follow ownership and party membership, and clear when the area ends.</summary>
    [Fact]
    public void Friendly_areas_follow_owner_party_and_clear_on_removal()
    {
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 5,
                    Pulses = 5,
                    PulseIntervalTicks = 10,
                    StayEffects = [new DamageEffect(1)],
                }
            )
        );
        var caster = field.Caster(1, 2, 2);
        var ally = field.Player(2, 3, 2);
        var stranger = field.Player(3, 5, 5);

        field.Cast(caster, 0, EntityHandle.None, 100);

        var areaKey = field.World.Entities.Key(field.AreaHandle());
        Assert.Contains(areaKey, field.World.Read<AreaFriends>(caster).Areas.ToArray());
        Assert.False(field.World.Has<AreaFriends>(ally));
        Assert.False(field.World.Has<AreaFriends>(stranger));

        Assert.True(
            field.Parties.TryInvite(
                new Core.Time.Tick(1),
                field.World.Entities.Key(caster),
                field.World.Entities.Key(ally),
                out _
            )
        );
        Assert.True(
            field.Parties.TryAccept(
                new Core.Time.Tick(2),
                field.World.Entities.Key(caster),
                field.World.Entities.Key(ally),
                out _
            )
        );
        field.Run(101);

        Assert.True(field.World.Read<AreaFriends>(ally).Contains(areaKey));
        Assert.True(field.World.Read<AreaFriends>(caster).Contains(areaKey));
        Assert.False(field.World.Has<AreaFriends>(stranger));

        using (var write = field.World.Write<VitalPools>(caster))
        {
            write.Value = new VitalPools(0, 0, 100, 50);
        }

        field.Run(102);

        Assert.Equal(0, field.AreaCount);
        Assert.False(field.World.Read<AreaFriends>(caster).Contains(areaKey));
        Assert.False(field.World.Read<AreaFriends>(ally).Contains(areaKey));
    }

    /// <summary>An area with no owner is never friendly to any player.</summary>
    [Fact]
    public void Environment_area_is_not_friendly()
    {
        var definition = Area(1, area =>
            area with
            {
                Shape = AreaShape.Circle,
                RadiusTiles = 2,
                WarningTicks = 5,
                Pulses = 5,
                PulseIntervalTicks = 10,
            }
        );
        var field = new Field(definition);
        var player = field.Player(1, 2, 2);
        field.Zone.AddCommand(
            new AreaSpawnRequest(
                definition.Id,
                EntityHandle.None,
                CoreSystemTestKit.Map,
                new TilePosition(2, 2).ToWorldCenter(),
                Direction.Down,
                0
            )
        );

        field.Run(100);

        Assert.Equal(1, field.AreaCount);
        Assert.False(field.World.Has<AreaFriends>(player));
    }

    /// <summary>A negative status leave effect is refused when the area has no live source.</summary>
    [Fact]
    public void Hostile_leave_status_effects_need_a_live_source()
    {
        var poison = TestStatus(1, "poison", StatusPolarity.Negative);
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 5,
                    PulseIntervalTicks = 10,
                    LeaveEffects = [new ApplyStatusEffect("poison", 100)],
                }
            ),
            statuses: [poison]
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Player(2, 3, 2);

        field.Cast(caster, 0, EntityHandle.None, 100);
        using (var write = field.World.Write<VitalPools>(caster))
        {
            write.Value = new VitalPools(0, 0, 100, 50);
        }

        field.Run(101);

        Assert.Equal(0, field.AreaCount);
        Assert.False(HasStatus(field, target, poison.Id));
        Assert.DoesNotContain(field.Zone.Events<AreaEffectEvent>().ToArray(), effect =>
            effect.Phase == AreaEffectPhase.Left
        );
    }

    /// <summary>A positive status leave effect still fires when its source died.</summary>
    [Fact]
    public void Positive_leave_status_effects_still_fire_when_source_dies()
    {
        var blessing = TestStatus(2, "blessing", StatusPolarity.Positive);
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 5,
                    PulseIntervalTicks = 10,
                    LeaveEffects = [new ApplyStatusEffect("blessing", 100)],
                }
            ),
            statuses: [blessing]
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Player(2, 3, 2);

        field.Cast(caster, 0, EntityHandle.None, 100);
        using (var write = field.World.Write<VitalPools>(caster))
        {
            write.Value = new VitalPools(0, 0, 100, 50);
        }

        field.Run(101);

        Assert.Equal(0, field.AreaCount);
        Assert.True(HasStatus(field, target, blessing.Id));
        Assert.Contains(field.Zone.Events<AreaEffectEvent>().ToArray(), effect => effect.Phase == AreaEffectPhase.Left);
    }

    /// <summary>Status removal and warps are refused as leave effects without a live source.</summary>
    [Fact]
    public void Status_removal_and_warp_leave_effects_need_a_live_source()
    {
        var haste = TestStatus(3, "haste", StatusPolarity.Positive);
        var field = new Field(
            Area(1, area =>
                area with
                {
                    Shape = AreaShape.Circle,
                    RadiusTiles = 2,
                    WarningTicks = 0,
                    Pulses = 5,
                    PulseIntervalTicks = 10,
                    LeaveEffects =
                    [
                        new RemoveStatusEffect("haste"),
                        new WarpEffect(CoreSystemTestKit.Map, new TilePosition(6, 6)),
                    ],
                }
            ),
            statuses: [haste]
        );
        var caster = field.Caster(1, 2, 2);
        var target = field.Player(2, 3, 2);
        field.World.Add(target, ActiveStatuses.Empty.WithSlot(0, new StatusInstance(haste.Id, default, 0, 0, 0, 1)));

        field.Cast(caster, 0, EntityHandle.None, 100);
        using (var write = field.World.Write<VitalPools>(caster))
        {
            write.Value = new VitalPools(0, 0, 100, 50);
        }

        field.Run(101);

        Assert.Equal(0, field.AreaCount);
        Assert.True(HasStatus(field, target, haste.Id));
        Assert.Equal(new TilePosition(3, 2), field.World.Read<Position>(target).Tile);
    }

    private static StatusDefinition TestStatus(int number, string key, StatusPolarity polarity) =>
        new()
        {
            Id = new ContentId<StatusDefinition>(Guid.Parse($"a2200002-0000-4000-8000-{number:D12}")),
            Name = new LocalizationKey("status.test." + key),
            Key = key,
            Polarity = polarity,
            DurationTicks = 100,
        };

    private static bool HasStatus(Field field, EntityHandle entity, ContentId<StatusDefinition> status)
    {
        if (!field.World.Has<ActiveStatuses>(entity))
        {
            return false;
        }

        foreach (var slot in field.World.Read<ActiveStatuses>(entity).Slots)
        {
            if (!slot.IsEmpty && slot.StatusId == status)
            {
                return true;
            }
        }

        return false;
    }

    private static void SetVitals(Field field, EntityHandle entity, int hp, int maxHp)
    {
        using var write = field.World.Write<VitalPools>(entity);
        write.Value = new VitalPools(hp, write.Value.Mp, maxHp, write.Value.MaxMp);
    }

    private static AreaDefinition Area(int number, Func<AreaDefinition, AreaDefinition> change) =>
        change(
            new AreaDefinition
            {
                Id = new ContentId<AreaDefinition>(Guid.Parse($"a2200000-0000-4000-8000-{number:D12}")),
                Name = new LocalizationKey("area.test.name"),
                Description = new LocalizationKey("area.test.description"),
            }
        );

    private static void Move(Field field, EntityHandle entity, TilePosition tile)
    {
        var previous = field.World.Read<Position>(entity);
        using (var write = field.World.Write<Position>(entity))
        {
            write.Value = previous with { World = tile.ToWorldCenter() };
        }

        field.Zone.Spatial.Move(entity, previous, field.World.Read<Position>(entity), collidable: false);
    }

    private sealed class Field
    {
        private readonly SpellDefinition[] _spells;

        internal Field(
            AreaDefinition? area,
            AreaDefinition[]? areas = null,
            MapFightRule fightRule = MapFightRule.Game,
            GameRules? rules = null,
            Func<TilePosition, bool>? blocked = null,
            StatusDefinition[]? statuses = null
        )
        {
            var allAreas = areas ?? [area!];
            _spells =
            [
                .. allAreas.Select(
                    (definition, index) =>
                        new SpellDefinition
                        {
                            Id = new ContentId<SpellDefinition>(Guid.Parse($"a2200001-0000-4000-8000-{index + 1:D12}")),
                            Name = new LocalizationKey("spell.test.name"),
                            Key = $"test_{index}",
                            Target = SpellTarget.Self,
                            RangeTiles = 0,
                            Area = definition.Id,
                        }
                ),
            ];

            var content = CoreSystemTestKit.NewContent(
                rules
                    ?? (
                        GameRules.Default with
                        {
                            FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
                        }
                    ),
                blocked: blocked,
                fightRule: fightRule
            );
            content = content.WithDefinitions(
                content.Definitions with
                {
                    Areas = new DefinitionCatalog<AreaDefinition>(allAreas),
                    Spells = new DefinitionCatalog<SpellDefinition>(_spells),
                    Statuses = statuses is null
                        ? content.Definitions.Statuses
                        : new DefinitionCatalog<StatusDefinition>(statuses),
                }
            );

            Content = content;
            Zone = CoreSystemTestKit.NewZone(content, withSystems: false);
            Parties = new PartyRegistry(PartyRules.Default);
            Spells = new SpellSystem(Parties);
            Areas = new AreaSystem(Parties);
            Effects = new EffectSystem(parties: Parties);
        }

        internal ContentSnapshot Content { get; }

        internal CoreZone Zone { get; }

        internal Simulation.Ecs.World World => Zone.World;

        internal PartyRegistry Parties { get; }

        internal SpellSystem Spells { get; }

        internal AreaSystem Areas { get; }

        internal EffectSystem Effects { get; }

        internal int AreaCount
        {
            get
            {
                var count = 0;
                foreach (var _ in World.Query<AreaState>())
                {
                    count++;
                }

                return count;
            }
        }

        internal TilePosition AreaTile()
        {
            foreach (var area in World.Query<AreaState>())
            {
                return World.Read<Position>(area).Tile;
            }

            return default;
        }

        internal EntityHandle AreaHandle()
        {
            foreach (var area in World.Query<AreaState>())
            {
                return area;
            }

            return EntityHandle.None;
        }

        internal EntityHandle Caster(int key, int x, int y)
        {
            var player = CoreSystemTestKit.AddPlayer(Zone, key, new TilePosition(x, y));
            var book = Spellbook.Empty;
            foreach (var spell in _spells)
            {
                Assert.True(book.TryLearn(spell.Id, out book));
            }

            World.Add(player, book);
            World.Add(player, Casting.Empty);
            return player;
        }

        internal EntityHandle Player(int key, int x, int y)
        {
            var player = CoreSystemTestKit.AddPlayer(Zone, key, new TilePosition(x, y));
            World.Add(player, Spellbook.Empty);
            World.Add(player, Casting.Empty);
            return player;
        }

        internal EntityHandle Npc(int key, int x, int y, int hp)
        {
            var npc = CoreSystemTestKit.AddNpc(Zone, key, new TilePosition(x, y), hp: hp);
            using (var write = World.Write<VitalPools>(npc))
            {
                write.Value = new VitalPools(hp, 0, hp, 0);
            }

            return npc;
        }

        internal void Cast(EntityHandle caster, int spellIndex, EntityHandle target, long tick)
        {
            Zone.AddCommand(new PlayerCommand<CastSpell>(caster, 1, new CastSpell(_spells[spellIndex].Id, target)));
            Run(tick);
        }

        internal void CastAll(EntityHandle caster, long tick)
        {
            for (var index = 0; index < _spells.Length; index++)
            {
                Zone.AddCommand(
                    new PlayerCommand<CastSpell>(
                        caster,
                        (uint)(index + 1),
                        new CastSpell(_spells[index].Id, EntityHandle.None)
                    )
                );
            }

            Run(tick);
        }

        internal void Run(long tick)
        {
            Zone.Boundary.OnPhaseEntering(SystemPhase.Simulation);
            var context = Zone.Context(tick);
            Spells.Execute(context);
            Areas.Execute(context);
            Effects.Execute(context);
            Zone.Boundary.OnPhaseCompleted(SystemPhase.Simulation, in context);
            Zone.Boundary.Commands.Clear();
        }

        internal int Hp(EntityHandle entity) => World.Read<VitalPools>(entity).Hp;
    }
}
