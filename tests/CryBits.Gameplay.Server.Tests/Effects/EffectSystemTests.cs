using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;
using CryBits.Testing.Fakes;

namespace CryBits.Gameplay.Server.Tests.Effects;

/// <summary>
/// Covers the deterministic effect system: every built-in kind, source attribution, ordering, and
/// the chain and application limits that stop looping effect chains.
/// </summary>
public sealed class EffectSystemTests
{
    private const int PlayerKey = 1;

    /// <summary>Damage lowers hit points, emits the damage fact with its source, and reports the applied effect.</summary>
    [Fact]
    public void Damage_applies_clamped_damage_with_source_attribution()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.PlainNpc, hp: 10);

        zone.AddCommand(new EffectRequest(player, npc, new DamageEffect(20)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(0, zone.World.Read<VitalPools>(npc).Hp);
        Assert.Equal(1, zone.World.Read<AttackState>(npc).LastHitTick);
        var damage = Assert.Single(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal(player, damage.Attacker);
        Assert.Equal(npc, damage.Victim);
        Assert.Equal(10, damage.Amount);
        Assert.False(damage.Critical);

        var applied = Assert.Single(zone.Events<EffectAppliedEvent>().ToArray());
        Assert.Equal(player, applied.Source);
        Assert.Equal(npc, applied.Target);
        Assert.Equal(EffectTypes.Damage, applied.Type.ToString());
        Assert.Equal(20, applied.Amount);
        Assert.Equal(0, applied.Depth);

        zone.RunPhase(SystemPhase.PostSimulation, 1);
        var died = Assert.Single(zone.Events<EntityDiedEvent>().ToArray());
        Assert.Equal(npc, died.Entity);
        Assert.Equal(player, died.Killer);
    }

    /// <summary>An effect with no source still reaches its explicit target.</summary>
    [Fact]
    public void Damage_without_a_source_still_applies()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.PlainNpc, hp: 10);

        zone.AddCommand(new EffectRequest(EntityHandle.None, npc, new DamageEffect(3)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(7, zone.World.Read<VitalPools>(npc).Hp);
    }

    /// <summary>Showing an effect reports where the target is, once, and only for an effect that exists.</summary>
    [Fact]
    public void Play_visual_reports_a_cue_at_the_target()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));
        var unknown = new ContentId<VisualEffectDefinition>(Guid.Parse("e27f0000-0000-4000-8000-0000000000ab"));

        zone.AddCommand(new EffectRequest(player, player, new PlayVisualEffect(InventoryTestKit.Sparkle)));
        zone.AddCommand(new EffectRequest(player, player, new PlayVisualEffect(unknown)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var cue = Assert.Single(zone.Events<VisualCueEvent>().ToArray());
        Assert.Equal(player, cue.Entity);
        Assert.Equal(InventoryTestKit.Sparkle, cue.Visual);
        Assert.Equal(zone.World.Read<Position>(player).World, cue.At);
    }

    /// <summary>Heal and change vital clamp into each pool's bounds and preserve signed changes.</summary>
    [Fact]
    public void Heal_and_change_vital_clamp_into_bounds()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1), hp: 95, mp: 5);

        zone.AddCommand(new EffectRequest(player, player, new HealEffect(20)));
        zone.AddCommand(new EffectRequest(player, player, new ChangeVitalEffect(VitalKind.Hp, -30)));
        zone.AddCommand(new EffectRequest(player, player, new ChangeVitalEffect(VitalKind.Mp, 100)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(new VitalPools(70, 50, 100, 50), zone.World.Read<VitalPools>(player));
        var applied = zone.Events<EffectAppliedEvent>().ToArray();
        Assert.Equal(3, applied.Length);
        Assert.Equal(EffectTypes.Heal, applied[0].Type.ToString());
        Assert.Equal(EffectTypes.ChangeVital, applied[1].Type.ToString());
        Assert.Equal(EffectTypes.ChangeVital, applied[2].Type.ToString());
    }

    /// <summary>Give item and take item move stacks through the inventory and fail all-or-nothing.</summary>
    [Theory]
    [InlineData(VitalKind.Hp)]
    [InlineData(VitalKind.Mp)]
    [InlineData(null)]
    public void No_harmful_effect_reaches_a_player_who_may_not_be_attacked(VitalKind? vital)
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(rules: GameRules.Default));
        var alice = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));
        var bruna = zone.AddPlayer(2, new TilePosition(2, 1));
        using (var write = zone.World.Write<VitalPools>(bruna))
        {
            write.Value = write.Value with { Mp = 5, MaxMp = 5 };
        }

        var before = zone.World.Read<VitalPools>(bruna);
        Effect effect = vital is { } pool ? new ChangeVitalEffect(pool, -3) : new DrainEffect(3, 100);

        zone.AddCommand(new EffectRequest(alice, bruna, effect));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(before, zone.World.Read<VitalPools>(bruna));
    }

    [Fact]
    public void Give_and_take_item_move_inventory_stacks()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));

        zone.AddCommand(new EffectRequest(player, player, new GiveItemEffect(InventoryTestKit.Elixir, 2)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(2, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Equal(EffectTypes.GiveItem, Assert.Single(zone.Events<EffectAppliedEvent>().ToArray()).Type.ToString());

        zone.AddCommand(new EffectRequest(player, player, new TakeItemEffect(InventoryTestKit.Elixir, 1)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Equal(EffectTypes.TakeItem, Assert.Single(zone.Events<EffectAppliedEvent>().ToArray()).Type.ToString());

        zone.AddCommand(new EffectRequest(player, player, new TakeItemEffect(InventoryTestKit.Elixir, 5)));
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Empty(zone.Events<EffectAppliedEvent>().ToArray());
    }

    /// <summary>Give experience awards through the experience fact and reaches the leveling system.</summary>
    [Fact]
    public void Give_experience_awards_through_leveling()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));

        zone.AddCommand(new EffectRequest(player, player, new GiveExperienceEffect(25)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        var applied = Assert.Single(zone.Events<EffectAppliedEvent>().ToArray());
        Assert.Equal(EffectTypes.GiveExperience, applied.Type.ToString());
        Assert.Equal(25, applied.Amount);
        zone.RunPhase(SystemPhase.PostSimulation, 1);

        Assert.Equal(25, zone.World.Read<ProgressionState>(player).Experience);
    }

    /// <summary>Warp moves the target to the destination map tile and emits the warp fact.</summary>
    [Fact]
    public void Warp_moves_entity_and_emits_warped_fact()
    {
        var content = InventoryTestKit.NewContent(includeWarpMap: true);
        var zone = InventoryTestKit.NewZone(content);
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));

        zone.AddCommand(
            new EffectRequest(player, player, new WarpEffect(CoreSystemTestKit.WarpMap, new TilePosition(3, 4)))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(CoreSystemTestKit.WarpMap, position.Map);
        Assert.Equal(new TilePosition(3, 4), position.Tile);

        var warped = Assert.Single(zone.Events<EntityWarpedEvent>().ToArray());
        Assert.Equal(player, warped.Entity);
        Assert.Equal(CoreSystemTestKit.Map, warped.FromMap);
        Assert.Equal(CoreSystemTestKit.WarpMap, warped.ToMap);
        Assert.Equal(new TilePosition(3, 4), warped.Position);

        var applied = Assert.Single(zone.Events<EffectAppliedEvent>().ToArray());
        Assert.Equal(EffectTypes.Warp, applied.Type.ToString());
    }

    /// <summary>A consumable whose effects all refuse to apply stays in the bag.</summary>
    [Fact]
    public void A_consumable_that_does_nothing_is_not_used_up()
    {
        var content = InventoryTestKit.NewContent(includeWarpMap: true);
        var items = content.Definitions.Items;
        Assert.True(items.TryGet(InventoryTestKit.Elixir, out var elixir));
        content = content.WithDefinitions(
            new DefinitionSet(
                content.Definitions.Classes,
                new DefinitionCatalog<ItemDefinition>([
                    elixir with
                    {
                        PotionExperience = 0,
                        Effects = [new ApplyStatusEffect("burning", 10)],
                    },
                ]),
                content.Definitions.Npcs,
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
        );
        var zone = InventoryTestKit.NewZone(content);
        var player = zone.AddPlayer(
            PlayerKey,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 2))
        );

        zone.AddCommand(new PlayerCommand<UseItem>(player, 7, new UseItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(2, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        var rejected = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(7u, rejected.Sequence);
    }

    /// <summary>A failed price refuses the whole use, so the item and the bag stay as they were.</summary>
    [Fact]
    public void Item_effects_that_move_items_apply_together_or_not_at_all()
    {
        var content = WithElixir(elixir =>
            elixir with
            {
                PotionExperience = 0,
                Effects = [new GiveItemEffect(InventoryTestKit.Gold, 10), new TakeItemEffect(InventoryTestKit.Rock, 1)],
            }
        );
        var zone = InventoryTestKit.NewZone(content);
        var player = zone.AddPlayer(
            PlayerKey,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 2))
        );

        zone.AddCommand(new PlayerCommand<UseItem>(player, 7, new UseItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(InventoryTestKit.Inventory((InventoryTestKit.Elixir, 2)), inventory);
    }

    /// <summary>A purchase in the same tick cannot take the place of an item that will be given back.</summary>
    [Fact]
    public void A_given_back_item_keeps_its_slot_when_something_else_arrives_the_same_tick()
    {
        var content = WithElixir(elixir =>
            elixir with
            {
                PotionExperience = 0,
                Effects = [new ApplyStatusEffect("burning", 10)],
            }
        );
        var trades = new TradeRegistry(TradeRules.Default, CoreSystemTestKit.Zone, new InMemoryTradeJournal(), 1);
        var zone = InventoryTestKit.NewZone(content, trades);
        var full = InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1));
        full = full.WithSlot(1, new ItemStack(InventoryTestKit.Gold, 500));
        for (var slot = 2; slot < full.Slots.Length; slot++)
        {
            full = full.WithSlot(slot, new ItemStack(InventoryTestKit.Sword, 1));
        }

        var player = zone.AddPlayer(
            PlayerKey,
            new TilePosition(1, 1),
            inventory: full,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(new PlayerCommand<UseItem>(player, 7, new UseItem(0)));
        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 8, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(full, zone.World.Read<InventoryState>(player));
    }

    private static ContentSnapshot WithElixir(Func<ItemDefinition, ItemDefinition> change)
    {
        var content = InventoryTestKit.NewContent();
        Assert.True(content.Definitions.Items.TryGet(InventoryTestKit.Elixir, out var elixir));
        Assert.True(content.Definitions.Items.TryGet(InventoryTestKit.Rock, out var rock));
        Assert.True(content.Definitions.Items.TryGet(InventoryTestKit.Gold, out var gold));
        Assert.True(content.Definitions.Items.TryGet(InventoryTestKit.Sword, out var sword));
        return content.WithDefinitions(
            new DefinitionSet(
                content.Definitions.Classes,
                new DefinitionCatalog<ItemDefinition>([change(elixir), rock, gold, sword]),
                content.Definitions.Npcs,
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
        );
    }

    /// <summary>A refused use keeps the item and tells only the player why, in words.</summary>
    [Fact]
    public void A_use_condition_refuses_the_item_and_says_why()
    {
        var content = InventoryTestKit.NewContent();
        Assert.True(content.Definitions.Items.TryGet(InventoryTestKit.Elixir, out var elixir));
        content = content.WithDefinitions(
            new DefinitionSet(
                content.Definitions.Classes,
                new DefinitionCatalog<ItemDefinition>([elixir with { UseConditions = [new LevelCondition(50)] }]),
                content.Definitions.Npcs,
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
        );
        var zone = InventoryTestKit.NewZone(content);
        var player = zone.AddPlayer(
            PlayerKey,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1))
        );

        zone.AddCommand(new PlayerCommand<UseItem>(player, 7, new UseItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        var notice = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal(ChatChannel.System, notice.Channel);
        Assert.Equal("Level is at least 50", notice.Message.ToString());
        Assert.True(notice.HasTarget);
    }

    /// <summary>Status apply and remove have no state yet, so they report no applied fact.</summary>
    [Fact]
    public void Apply_and_remove_status_are_not_reported_without_status_state()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));

        zone.AddCommand(new EffectRequest(player, player, new ApplyStatusEffect("burning", 10)));
        zone.AddCommand(new EffectRequest(player, player, new RemoveStatusEffect("burning")));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Empty(zone.Events<EffectAppliedEvent>().ToArray());
    }

    /// <summary>A warp to a map in another zone is refused instead of moving the entity across zones.</summary>
    [Fact]
    public void Warp_to_another_zone_is_refused()
    {
        var baseContent = InventoryTestKit.NewContent(includeWarpMap: true);
        var maps = baseContent.Maps.Items;
        var moved = new MapContent(
            maps[1].Definition with
            {
                Zone = new ZoneId(Guid.Parse("99999999-0000-4000-8000-000000000009")),
            },
            maps[1].Chunks
        );
        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            baseContent.Definitions,
            new MapCatalog([maps[0], moved]),
            baseContent.Assets,
            baseContent.Rules,
            baseContent.Localization
        );
        var zone = InventoryTestKit.NewZone(content);
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));
        var before = zone.World.Read<Position>(player);

        zone.AddCommand(
            new EffectRequest(player, player, new WarpEffect(CoreSystemTestKit.WarpMap, new TilePosition(3, 4)))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(before, zone.World.Read<Position>(player));
        Assert.Empty(zone.Events<EntityWarpedEvent>().ToArray());
        Assert.Empty(zone.Events<EffectAppliedEvent>().ToArray());
    }

    /// <summary>An effect discriminator that does not fit FixedString64 is refused before its handler runs.</summary>
    [Fact]
    public void Oversized_effect_discriminator_is_guarded_before_the_handler()
    {
        var handlers = EffectHandlerRegistry.BuiltIn.Register(new OversizedEffectHandler());
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(), handlers: handlers);
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1), hp: 50);

        zone.AddCommand(new EffectRequest(player, player, new OversizedEffect()));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(50, zone.World.Read<VitalPools>(player).Hp);
        Assert.Empty(zone.Events<EffectAppliedEvent>().ToArray());
    }

    /// <summary>Two effects on one target apply in the request insertion order.</summary>
    [Fact]
    public void Effects_apply_in_request_order()
    {
        var forward = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var forwardPlayer = forward.AddPlayer(PlayerKey, new TilePosition(1, 1), hp: 50);
        forward.AddCommand(new EffectRequest(forwardPlayer, forwardPlayer, new HealEffect(100)));
        forward.AddCommand(new EffectRequest(forwardPlayer, forwardPlayer, new DamageEffect(20)));
        forward.RunPhase(SystemPhase.Simulation, 1);

        var reverse = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var reversePlayer = reverse.AddPlayer(PlayerKey, new TilePosition(1, 1), hp: 50);
        reverse.AddCommand(new EffectRequest(reversePlayer, reversePlayer, new DamageEffect(20)));
        reverse.AddCommand(new EffectRequest(reversePlayer, reversePlayer, new HealEffect(100)));
        reverse.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(80, forward.World.Read<VitalPools>(forwardPlayer).Hp);
        Assert.Equal(100, reverse.World.Read<VitalPools>(reversePlayer).Hp);
    }

    /// <summary>A dead source or target applies nothing.</summary>
    [Fact]
    public void Dead_source_or_target_is_ignored()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var deadPlayer = zone.AddPlayer(PlayerKey, new TilePosition(1, 1), hp: 0);
        var livePlayer = zone.AddPlayer(2, new TilePosition(2, 1), hp: 50);

        zone.AddCommand(new EffectRequest(deadPlayer, livePlayer, new HealEffect(20)));
        zone.AddCommand(new EffectRequest(livePlayer, deadPlayer, new HealEffect(20)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Empty(zone.Events<EffectAppliedEvent>().ToArray());
        Assert.Equal(50, zone.World.Read<VitalPools>(livePlayer).Hp);
        Assert.Equal(0, zone.World.Read<VitalPools>(deadPlayer).Hp);
    }

    /// <summary>A self-enqueuing chain stops at the configured depth and reports each applied depth once.</summary>
    [Fact]
    public void Chain_depth_limit_stops_a_self_enqueuing_effect()
    {
        var handlers = EffectHandlerRegistry.BuiltIn.Register(new LoopEffectHandler());
        var zone = InventoryTestKit.NewZone(
            InventoryTestKit.NewContent(),
            handlers: handlers,
            maxChainDepth: 3,
            maxApplicationsPerTick: 64
        );
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));

        zone.AddCommand(new EffectRequest(player, player, new LoopEffect()));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var applied = zone.Events<EffectAppliedEvent>().ToArray();
        Assert.Equal(4, applied.Length);
        Assert.Equal([0, 1, 2, 3], [.. applied.Select(static fact => fact.Depth)]);
        Assert.All(applied, static fact => Assert.Equal("test.loop", fact.Type.ToString()));
        Assert.All(applied, fact => Assert.Equal(player, fact.Target));
    }

    /// <summary>A branching chain is bounded by the per-tick application limit.</summary>
    [Fact]
    public void Application_limit_bounds_a_branching_chain()
    {
        var handlers = EffectHandlerRegistry.BuiltIn.Register(new BranchEffectHandler());
        var zone = InventoryTestKit.NewZone(
            InventoryTestKit.NewContent(),
            handlers: handlers,
            maxChainDepth: 20,
            maxApplicationsPerTick: 5
        );
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1));

        zone.AddCommand(new EffectRequest(player, player, new BranchEffect(2)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var applied = zone.Events<EffectAppliedEvent>().ToArray();
        Assert.Equal(5, applied.Length);
        Assert.Equal([0, 1, 1, 2, 2], [.. applied.Select(static fact => fact.Depth)]);
    }

    /// <summary>An effect with no registered handler is ignored without mutating state.</summary>
    [Fact]
    public void Unregistered_effect_handler_is_ignored()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(PlayerKey, new TilePosition(1, 1), hp: 50);

        zone.AddCommand(new EffectRequest(player, player, new UnregisteredEffect()));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Empty(zone.Events<EffectAppliedEvent>().ToArray());
        Assert.Equal(50, zone.World.Read<VitalPools>(player).Hp);
    }

    private sealed record LoopEffect : Effect
    {
        public override string Type => "test.loop";
    }

    private sealed class LoopEffectHandler : IEffectHandler<LoopEffect>
    {
        public bool Apply(EffectContext context, LoopEffect effect)
        {
            _ = context.Enqueue(context.Target, effect);
            return true;
        }
    }

    private sealed record BranchEffect(int FanOut) : Effect
    {
        public override string Type => "test.branch";
    }

    private sealed class BranchEffectHandler : IEffectHandler<BranchEffect>
    {
        public bool Apply(EffectContext context, BranchEffect effect)
        {
            for (var index = 0; index < effect.FanOut; index++)
            {
                _ = context.Enqueue(context.Target, effect);
            }

            return true;
        }
    }

    private sealed record UnregisteredEffect : Effect
    {
        public override string Type => "test.unregistered";
    }

    private sealed record OversizedEffect : Effect
    {
        public override string Type => new('a', 65);
    }

    private sealed class OversizedEffectHandler : IEffectHandler<OversizedEffect>
    {
        public bool Apply(EffectContext context, OversizedEffect effect)
        {
            var vitals = context.World.Read<VitalPools>(context.Target);
            using var write = context.World.Write<VitalPools>(context.Target);
            write.Value = vitals with { Hp = Math.Max(0, vitals.Hp - 10) };
            return true;
        }
    }
}
