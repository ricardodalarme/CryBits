using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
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
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Game;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Areas;

/// <summary>Covers trap content runtime: visibility, detection, triggering, limits, cooldowns, rules and cleanup.</summary>
public sealed class TrapTests
{
    private static readonly ContentId<StatusDefinition> DetectStatusId = new(
        Guid.Parse("a2204000-0000-4000-8000-000000000001")
    );

    private static readonly ContentId<StatusDefinition> InvisibleStatusId = new(
        Guid.Parse("a2204000-0000-4000-8000-000000000002")
    );

    /// <summary>A trap triggers once on an enemy, credits its owner, and never hurts its owner or party.</summary>
    [Fact]
    public void Trap_triggers_once_on_an_enemy_and_never_on_owner_or_party()
    {
        var field = new TrapField(Trap());
        var owner = field.Caster(1, 2, 2);
        var ally = field.Player(2, 3, 2);
        var enemy = field.Player(3, 5, 5);
        Assert.True(
            field.Parties.TryInvite(
                new Core.Time.Tick(1),
                field.World.Entities.Key(owner),
                field.World.Entities.Key(ally),
                out _
            )
        );
        Assert.True(
            field.Parties.TryAccept(
                new Core.Time.Tick(2),
                field.World.Entities.Key(owner),
                field.World.Entities.Key(ally),
                out _
            )
        );

        field.CastTrap(owner, 100);
        var trapKey = field.World.Entities.Key(field.TrapHandle());
        Assert.Contains(trapKey, field.World.Read<AreaFriends>(owner).Areas.ToArray());
        Assert.Contains(trapKey, field.World.Read<AreaFriends>(ally).Areas.ToArray());

        field.Move(ally, new TilePosition(3, 2));
        field.Run(101);
        Assert.Equal(100, field.Hp(ally));
        Assert.Equal(1, field.TrapCount);

        field.Move(enemy, new TilePosition(2, 3));
        field.Run(102);

        Assert.Equal(80, field.Hp(enemy));
        Assert.Equal(0, field.TrapCount);
        var damage = Assert.Single(field.Zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(owner, damage.Attacker);
        Assert.Equal(enemy, damage.Victim);
        Assert.Equal(20, damage.Amount);
        var fact = Assert.Single(field.Zone.Events<AreaEffectEvent>().ToArray());
        Assert.Equal(owner, fact.Source);
        Assert.Equal(enemy, fact.Target);
        Assert.Equal(AreaEffectPhase.Entered, fact.Phase);

        field.Run(103);
        Assert.Equal(80, field.Hp(enemy));
        Assert.Equal(0, field.TrapCount);
    }

    /// <summary>An enemy without detection cannot see a trap; a status or perception check reveals it.</summary>
    [Fact]
    public void Detection_status_and_perception_reveal_a_trap_to_an_enemy()
    {
        var field = new TrapField(Trap());
        var owner = field.Caster(1, 2, 2);
        var ally = field.Player(2, 3, 5);
        var enemy = field.Player(3, 2, 6);
        field.CastTrap(owner, 100);
        var trap = field.TrapHandle();
        var ownerKey = field.World.Entities.Key(owner);
        Assert.False(TrapSight.Hidden(field.Content, field.World, owner, [], trap));
        Assert.False(TrapSight.Hidden(field.Content, field.World, ally, [ownerKey], trap));
        Assert.True(TrapSight.Hidden(field.Content, field.World, enemy, [], trap));

        field.AddStatus(enemy, DetectStatus);
        Assert.False(TrapSight.Hidden(field.Content, field.World, enemy, [], trap));

        var perceptive = field.Player(4, 2, 6);
        using (var write = field.World.Write<ProgressionState>(perceptive))
        {
            write.Value = write.Value with { Will = 20 };
        }

        Assert.False(TrapSight.Hidden(field.Content, field.World, perceptive, [], trap));
        var far = field.Player(5, 7, 7);
        field.AddStatus(far, DetectStatus);
        Assert.True(TrapSight.Hidden(field.Content, field.World, far, [], trap));
    }

    /// <summary>A hidden owner retires the friendly trap key and hides the trap from the party.</summary>
    [Fact]
    public void Hiding_the_owner_retires_friendly_keys_and_hides_the_trap_from_party()
    {
        var field = new TrapField(Trap());
        var owner = field.Caster(1, 2, 2);
        var ally = field.Player(2, 3, 2);
        Assert.True(
            field.Parties.TryInvite(
                new Core.Time.Tick(1),
                field.World.Entities.Key(owner),
                field.World.Entities.Key(ally),
                out _
            )
        );
        Assert.True(
            field.Parties.TryAccept(
                new Core.Time.Tick(2),
                field.World.Entities.Key(owner),
                field.World.Entities.Key(ally),
                out _
            )
        );
        field.CastTrap(owner, 100);
        var trap = field.TrapHandle();
        Assert.Contains(field.World.Entities.Key(trap), field.World.Read<AreaFriends>(ally).Areas.ToArray());

        field.AddStatus(owner, InvisibleStatus);
        field.Run(101);

        Assert.False(field.World.Read<AreaFriends>(ally).Contains(field.World.Entities.Key(trap)));
        var ownerKey = field.World.Entities.Key(owner);
        Assert.True(TrapSight.Hidden(field.Content, field.World, ally, [ownerKey], trap));
        Assert.False(TrapSight.Hidden(field.Content, field.World, owner, [], trap));
    }

    /// <summary>A player can own at most the trap definition's limit.</summary>
    [Fact]
    public void Trap_limit_per_owner_is_enforced()
    {
        var field = new TrapField(Trap() with { MaxPerOwner = 2 });
        var owner = field.Caster(1, 2, 2);

        field.CastTrap(owner, 100);
        field.CastTrap(owner, 101);
        field.CastTrap(owner, 102);
        Assert.Equal(2, field.TrapCount);

        // A direct module request beyond the limit is guarded by the area system too.
        field.Zone.AddCommand(
            new AreaSpawnRequest(
                field.TrapId,
                owner,
                CoreSystemTestKit.Map,
                new TilePosition(2, 2).ToWorldCenter(),
                Direction.Down,
                0
            )
        );
        field.Run(103);
        Assert.Equal(2, field.TrapCount);
    }

    /// <summary>A cast at the owner's trap limit is refused before paying or starting cooldown.</summary>
    [Fact]
    public void Trap_cast_at_limit_is_refused_before_paying()
    {
        var field = new TrapField(Trap() with { MaxPerOwner = 1 }, spellManaCost: 10, spellCooldownTicks: 30);
        var owner = field.Caster(1, 2, 2);
        var enemy = field.Player(2, 5, 5);

        field.CastTrap(owner, 100);
        Assert.Equal(40, field.Mp(owner));
        Assert.Equal(1, field.TrapCount);
        Assert.Equal(130, Assert.Single(field.World.Read<Spellbook>(owner).Known).ReadyAtTick.Value);

        field.CastTrap(owner, 130);
        var rejected = Assert.Single(field.Zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.TrapLimit, rejected.Reason);
        Assert.Empty(field.Zone.Events<SpellEvent>().ToArray());
        Assert.Equal(40, field.Mp(owner));
        Assert.Equal(1, field.TrapCount);
        Assert.Equal(130, Assert.Single(field.World.Read<Spellbook>(owner).Known).ReadyAtTick.Value);

        field.Move(enemy, new TilePosition(2, 3));
        field.Run(131);
        Assert.Equal(0, field.TrapCount);
        field.Move(enemy, new TilePosition(5, 5));
        field.CastTrap(owner, 132);
        Assert.Equal(30, field.Mp(owner));
        Assert.Equal(1, field.TrapCount);
    }

    /// <summary>Two enemies entering a one-shot trap in the same tick trigger it once.</summary>
    [Fact]
    public void Two_enemies_entering_in_the_same_tick_trigger_the_trap_once()
    {
        var field = new TrapField(Trap());
        var owner = field.Caster(1, 2, 2);
        var first = field.Player(2, 5, 5);
        var second = field.Player(3, 6, 6);
        field.CastTrap(owner, 100);
        field.Move(first, new TilePosition(2, 3));
        field.Move(second, new TilePosition(3, 2));
        field.Run(101);

        Assert.Equal(0, field.TrapCount);
        Assert.Equal(180, field.Hp(first) + field.Hp(second));
        Assert.Single(field.Zone.Events<DamageDealtEvent>().ToArray());
    }

    /// <summary>An NPC can own a trap that hits a player, and a player trap hits an NPC.</summary>
    [Fact]
    public void Trap_works_for_an_npc_owner_and_against_an_npc_target()
    {
        var npcOwned = new TrapField(Trap());
        var npcOwner = npcOwned.Npc(1, 2, 2, hp: 100);
        var playerEnemy = npcOwned.Player(2, 3, 2);
        npcOwned.SpawnTrap(npcOwner, 100, 2, 2);
        Assert.Equal(80, npcOwned.Hp(playerEnemy));
        Assert.Equal(0, npcOwned.TrapCount);

        var playerOwned = new TrapField(Trap());
        var playerOwner = playerOwned.Caster(1, 2, 2);
        var npcEnemy = playerOwned.Npc(2, 3, 2, hp: 100);
        playerOwned.CastTrap(playerOwner, 100);
        Assert.Equal(80, playerOwned.Hp(npcEnemy));
        Assert.Equal(0, playerOwned.TrapCount);
    }

    /// <summary>A reusable trap waits out its cooldown before it can trigger again.</summary>
    [Fact]
    public void Reusable_trap_honours_its_cooldown_without_duplicate_triggers()
    {
        var field = new TrapField(Trap() with { Pulses = 0, PulseIntervalTicks = 5, MaxPerOwner = 1 });
        var owner = field.Caster(1, 2, 2);
        var enemy = field.Player(2, 5, 5);
        field.CastTrap(owner, 100);

        field.Move(enemy, new TilePosition(2, 3));
        field.Run(101);
        Assert.Equal(80, field.Hp(enemy));
        Assert.Equal(1, field.TrapCount);

        field.Move(enemy, new TilePosition(5, 5));
        field.Run(102);
        field.Move(enemy, new TilePosition(2, 3));
        field.Run(103);
        Assert.Equal(80, field.Hp(enemy));

        field.Move(enemy, new TilePosition(5, 5));
        field.Run(104);
        field.Move(enemy, new TilePosition(2, 3));
        field.Run(105);
        Assert.Equal(80, field.Hp(enemy));

        field.Move(enemy, new TilePosition(5, 5));
        field.Run(106);
        field.Move(enemy, new TilePosition(2, 3));
        field.Run(107);
        Assert.Equal(60, field.Hp(enemy));
        Assert.Equal(1, field.TrapCount);
    }

    /// <summary>A trap follows safe-area and PvP rules.</summary>
    [Fact]
    public void Trap_follows_safe_area_and_pvp_rules()
    {
        var safeField = new TrapField(Trap(), fightRule: MapFightRule.Safe);
        var safeOwner = safeField.Caster(1, 2, 2);
        var safeEnemy = safeField.Player(2, 3, 3);
        safeField.CastTrap(safeOwner, 100);
        safeField.Move(safeEnemy, new TilePosition(2, 3));
        safeField.Run(101);
        Assert.Equal(100, safeField.Hp(safeEnemy));
        Assert.Equal(1, safeField.TrapCount);

        var pvpField = new TrapField(Trap());
        var pvpOwner = pvpField.Caster(1, 2, 2);
        var pvpEnemy = pvpField.Player(2, 3, 3);
        pvpField.CastTrap(pvpOwner, 100);
        pvpField.Move(pvpEnemy, new TilePosition(2, 3));
        pvpField.Run(101);
        Assert.Equal(80, pvpField.Hp(pvpEnemy));
        Assert.Equal(0, pvpField.TrapCount);
    }

    /// <summary>A trap is removed when its owner dies, changes map or disconnects.</summary>
    [Theory]
    [InlineData("death")]
    [InlineData("warp")]
    [InlineData("disconnect")]
    public void Trap_cleans_up_when_its_owner_dies_warps_or_leaves(string cause)
    {
        var field = new TrapField(Trap(), includeWarpMap: true);
        var owner = field.Caster(1, 2, 2);
        field.CastTrap(owner, 100);
        Assert.Equal(1, field.TrapCount);

        if (cause == "death")
        {
            using var write = field.World.Write<VitalPools>(owner);
            write.Value = new VitalPools(0, 0, 100, 50);
        }
        else if (cause == "warp")
        {
            using var write = field.World.Write<Position>(owner);
            write.Value = write.Value with { Map = CoreSystemTestKit.WarpMap };
        }
        else
        {
            field.Zone.Spatial.Remove(owner);
            _ = field.World.Destroy(owner);
        }

        field.Run(101);

        Assert.Equal(0, field.TrapCount);
    }

    /// <summary>Every trap shape triggers only an enemy standing inside its edge geometry.</summary>
    [Theory]
    [InlineData(AreaShape.Circle, 4, 4, 5, 4, 6, 4)]
    [InlineData(AreaShape.Line, 4, 4, 4, 5, 4, 7)]
    [InlineData(AreaShape.Cone, 3, 2, 3, 3, 6, 3)]
    [InlineData(AreaShape.Rectangle, 3, 2, 4, 2, 5, 2)]
    public void Trap_shapes_use_the_area_edge_geometry(
        AreaShape shape,
        int ownerX,
        int ownerY,
        int insideX,
        int insideY,
        int outsideX,
        int outsideY
    )
    {
        var definition = Trap() with
        {
            Shape = shape,
            RadiusTiles = 1,
            LengthTiles = 2,
            WidthTiles = 2,
            HeightTiles = 2,
            EnterEffects = [new DamageEffect(10)],
        };
        var insideField = new TrapField(definition);
        var insideOwner = insideField.Caster(1, ownerX, ownerY);
        var insideEnemy = insideField.Player(2, 0, 0);
        insideField.CastTrap(insideOwner, 100);
        insideField.Move(insideEnemy, new TilePosition(insideX, insideY));
        insideField.Run(101);
        Assert.Equal(90, insideField.Hp(insideEnemy));
        Assert.Equal(0, insideField.TrapCount);

        var outsideField = new TrapField(definition);
        var outsideOwner = outsideField.Caster(1, ownerX, ownerY);
        var outsideEnemy = outsideField.Player(2, 0, 0);
        outsideField.CastTrap(outsideOwner, 100);
        outsideField.Move(outsideEnemy, new TilePosition(outsideX, outsideY));
        outsideField.Run(101);
        Assert.Equal(100, outsideField.Hp(outsideEnemy));
        Assert.Equal(1, outsideField.TrapCount);
    }

    /// <summary>The same seed produces the same trap trigger outcome.</summary>
    [Fact]
    public void Trap_trigger_repeats_for_the_same_seed()
    {
        static (int Hp, int Traps, ulong Hash) Run()
        {
            var field = new TrapField(Trap());
            var owner = field.Caster(1, 2, 2);
            var enemy = field.Player(2, 5, 5);
            field.CastTrap(owner, 100);
            field.Move(enemy, new TilePosition(2, 3));
            field.Run(101);
            return (field.Hp(enemy), field.TrapCount, ZoneStateHash.Compute(field.World));
        }

        Assert.Equal(Run(), Run());
    }

    private static StatusDefinition DetectStatus =>
        new()
        {
            Id = DetectStatusId,
            Name = new LocalizationKey("status.detect_traps"),
            Key = "detect_traps",
            Polarity = StatusPolarity.Positive,
        };

    private static StatusDefinition InvisibleStatus =>
        new()
        {
            Id = InvisibleStatusId,
            Name = new LocalizationKey("status.invisible_test"),
            Key = "invisible_test",
            Polarity = StatusPolarity.Positive,
            Restrictions = StatusRestriction.Invisible,
        };

    private static AreaDefinition Trap() =>
        new()
        {
            Id = new ContentId<AreaDefinition>(Guid.Parse("a2202000-0000-4000-8000-000000000002")),
            Name = new LocalizationKey("area.trap"),
            Description = new LocalizationKey("area.trap.description"),
            IsTrap = true,
            Shape = AreaShape.Circle,
            RadiusTiles = 2,
            LengthTiles = 1,
            WidthTiles = 1,
            HeightTiles = 1,
            WarningTicks = 0,
            Pulses = 1,
            PulseIntervalTicks = 10,
            Targets = AreaTargets.Enemies,
            MaxPerOwner = 2,
            DetectionStatusKey = "detect_traps",
            PerceptionStatKey = "will",
            PerceptionDifficulty = 10,
            DetectionRadiusTiles = 6,
            EnterEffects = [new DamageEffect(20)],
        };

    private sealed class TrapField
    {
        private static readonly ContentId<SpellDefinition> TrapSpellId = new(
            Guid.Parse("a2202001-0000-4000-8000-000000000002")
        );

        internal TrapField(
            AreaDefinition trap,
            MapFightRule fightRule = MapFightRule.Game,
            bool includeWarpMap = false,
            int spellManaCost = 0,
            int spellCooldownTicks = 0
        )
        {
            TrapId = trap.Id;
            var content = CoreSystemTestKit.NewContent(
                GameRules.Default with
                {
                    FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
                },
                includeWarpMap: includeWarpMap,
                fightRule: fightRule
            );
            var spell = new SpellDefinition
            {
                Id = TrapSpellId,
                Name = new LocalizationKey("spell.test_trap"),
                Key = "test_trap",
                Target = SpellTarget.Self,
                RangeTiles = 0,
                ManaCost = spellManaCost,
                CooldownTicks = spellCooldownTicks,
                Area = trap.Id,
            };
            Content = content.WithDefinitions(
                content.Definitions with
                {
                    Areas = new DefinitionCatalog<AreaDefinition>([trap]),
                    Spells = new DefinitionCatalog<SpellDefinition>([spell]),
                    Statuses = new DefinitionCatalog<StatusDefinition>([DetectStatus, InvisibleStatus]),
                }
            );
            Zone = CoreSystemTestKit.NewZone(Content, withSystems: false);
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

        internal ContentId<AreaDefinition> TrapId { get; }

        internal int TrapCount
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

        internal EntityHandle TrapHandle()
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
            Assert.True(book.TryLearn(TrapSpellId, out book));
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
            using var write = World.Write<VitalPools>(npc);
            write.Value = new VitalPools(hp, 0, hp, 0);
            return npc;
        }

        internal void CastTrap(EntityHandle caster, long tick)
        {
            Zone.AddCommand(new PlayerCommand<CastSpell>(caster, 1, new CastSpell(TrapSpellId, EntityHandle.None)));
            Run(tick);
        }

        internal void SpawnTrap(EntityHandle source, long tick, int x, int y)
        {
            Zone.AddCommand(
                new AreaSpawnRequest(
                    TrapId,
                    source,
                    CoreSystemTestKit.Map,
                    new TilePosition(x, y).ToWorldCenter(),
                    Direction.Down,
                    0
                )
            );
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

        internal int Mp(EntityHandle entity) => World.Read<VitalPools>(entity).Mp;

        internal void Move(EntityHandle entity, TilePosition tile)
        {
            var previous = World.Read<Position>(entity);
            using (var write = World.Write<Position>(entity))
            {
                write.Value = previous with { World = tile.ToWorldCenter() };
            }

            Zone.Spatial.Move(entity, previous, World.Read<Position>(entity), collidable: false);
        }

        internal void AddStatus(EntityHandle entity, StatusDefinition definition)
        {
            var statuses = World.Has<ActiveStatuses>(entity)
                ? World.Read<ActiveStatuses>(entity)
                : ActiveStatuses.Empty;
            statuses = statuses.WithSlot(0, new StatusInstance(definition.Id, default, 0, 0, 0, 1));
            if (World.Has<ActiveStatuses>(entity))
            {
                using var write = World.Write<ActiveStatuses>(entity);
                write.Value = statuses;
            }
            else
            {
                World.Add(entity, statuses);
            }
        }
    }
}
