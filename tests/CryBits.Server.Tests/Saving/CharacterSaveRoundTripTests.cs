using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Server.Tests.Integration;
using CryBits.Simulation.Zones;
using CsCheck;

namespace CryBits.Server.Tests.Saving;

/// <summary>Everything a character owns is the same after it is saved to a database and loaded again.</summary>
public sealed class CharacterSaveRoundTripTests
{
    private static readonly Guid[] Items =
    [
        Guid.Parse("10000000-0000-4000-8000-000000000001"),
        Guid.Parse("10000000-0000-4000-8000-000000000002"),
        Guid.Parse("10000000-0000-4000-8000-000000000003"),
    ];

    private static readonly ContentId<StatusDefinition> Blessing = new(
        Guid.Parse("30000000-0000-4000-8000-000000000001")
    );

    private sealed record Sample(
        (int Slot, int Item, int Amount)[] Bag,
        int[] Worn,
        int[] Rings,
        (int Slot, int Item, bool Spell)[] Hotbar,
        (int Slot, int Quest, int Kills, bool Done)[] Quests,
        (int Level, long Experience, int Points, int Spent) Progress,
        (int Luck, int Wit) Stats,
        (int Hp, int Mp) Vitals,
        (int Rage, int Focus) Pools,
        (int Stacks, int Shield) Status,
        (int Slot, int Spell)[] Spells,
        int Reward
    );

    private static readonly Gen<Sample> Samples =
        from bag in Gen.Select(Gen.Int[0, InventoryState.Capacity - 1], Gen.Int[0, 2], Gen.Int[1, 99]).Array[0, 8]
        from worn in Gen.Int[0, 2].Array[0, 3]
        from rings in Gen.Int[0, 2].Array[0, 2]
        from hotbar in Gen.Select(Gen.Int[0, HotbarState.Capacity - 1], Gen.Int[0, 2], Gen.Bool).Array[0, 4]
        from quests in Gen.Select(Gen.Int[0, QuestLog.Capacity - 1], Gen.Int[0, 2], Gen.Int[0, 9], Gen.Bool).Array[0, 4]
        from progress in Gen.Select(Gen.Int[1, 60], Gen.Long[0, 1_000_000], Gen.Int[0, 20], Gen.Int[0, 30])
        from stats in Gen.Select(Gen.Int[0, 50], Gen.Int[0, 50])
        from vitals in Gen.Select(Gen.Int[1, 100], Gen.Int[0, 30])
        from pools in Gen.Select(Gen.Int[0, 100], Gen.Int[0, 100])
        from status in Gen.Select(Gen.Int[0, 3], Gen.Int[0, 50])
        from spells in Gen.Select(Gen.Int[0, Spellbook.Capacity - 1], Gen.Int[0, 2]).Array[0, 4]
        from reward in Gen.Int[0, 5]
        select new Sample(bag, worn, rings, hotbar, quests, progress, stats, vitals, pools, status, spells, reward);

    [Fact]
    public async Task Every_saved_component_returns_after_a_database_round_trip()
    {
        var ct = TestContext.Current.CancellationToken;
        var content = Content("luck", "wit");
        var account = TestData.Account();
        await using var harness = await SaveHarness.CreateAsync(account, ct);
        var number = 0;

        await Samples.SampleAsync(
            async sample =>
            {
                var record = await harness.CreateAsync(
                    TestData.Character(
                        $"Hero{Interlocked.Increment(ref number)}",
                        account.Id,
                        Guid.CreateVersion7()
                    ) with
                    {
                        Version = 0,
                    },
                    ct
                );
                var (zone, handle) = SaveHarness.Spawn(content, record);
                Apply(sample, zone, handle);
                var expected = Read(zone, handle);

                var saved = await harness.SaveAsync(content, zone, record, ct);
                var (again, returned) = SaveHarness.Spawn(content, saved);

                Assert.Equal(expected, Read(again, returned));
            },
            iter: 40,
            threads: 1
        );
    }

    [Fact]
    public async Task Stats_follow_their_key_and_survive_content_that_no_longer_defines_them()
    {
        var ct = TestContext.Current.CancellationToken;
        var account = TestData.Account();
        await using var harness = await SaveHarness.CreateAsync(account, ct);
        var record = await harness.CreateAsync(TestData.Character("Kay", account.Id) with { Version = 0 }, ct);

        var first = Content("luck", "wit");
        var (zone, handle) = SaveHarness.Spawn(first, record);
        using (var progression = zone.World.Write<ProgressionState>(handle))
        {
            progression.Value = progression.Value with { CustomStats = StatValues.Zero.With(0, 11).With(1, 22) };
        }

        var saved = await harness.SaveAsync(first, zone, record, ct);

        // "luck" is gone and "wit" moved to the front.
        var second = Content("wit");
        var (later, laterHandle) = SaveHarness.Spawn(second, saved);
        Assert.Equal(22, later.World.Read<ProgressionState>(laterHandle).CustomStats.Get(0));
        saved = await harness.SaveAsync(second, later, saved, ct);

        var (last, lastHandle) = SaveHarness.Spawn(Content("wit", "luck"), saved);
        var values = last.World.Read<ProgressionState>(lastHandle).CustomStats;
        Assert.Equal((22, 11), (values.Get(0), values.Get(1)));
    }

    private static void Apply(Sample sample, ZoneState zone, EntityHandle handle)
    {
        var bag = InventoryState.Empty;
        foreach (var (slot, item, amount) in sample.Bag)
        {
            bag = bag.WithSlot(slot, new ItemStack(new(Items[item]), amount));
        }

        var worn = EquipmentState.Empty;
        for (var index = 0; index < sample.Worn.Length; index++)
        {
            worn = worn.With((EquipmentSlot)index, new ItemStack(new(Items[sample.Worn[index]]), 1));
        }

        for (var copy = 0; copy < sample.Rings.Length; copy++)
        {
            worn = worn.With(
                EquipmentSlotCatalog.BuiltInCapacity + copy,
                new ItemStack(new(Items[sample.Rings[copy]]), 1)
            );
        }

        var hotbar = HotbarState.Empty;
        foreach (var (slot, item, spell) in sample.Hotbar)
        {
            hotbar = hotbar.With(slot, new HotbarSlot(new(Items[item]), spell ? SlotType.Spell : SlotType.Inventory));
        }

        var quests = default(QuestLog);
        foreach (var (slot, quest, kills, done) in sample.Quests)
        {
            quests = quests.With(slot, new QuestEntry(new(Items[quest]), kills, kills + 1, 0, 2, done));
        }

        var book = Spellbook.Empty;
        foreach (var (slot, spell) in sample.Spells)
        {
            book = book.WithSlot(slot, new SpellSlot(new(Items[spell]), Tick.Zero));
        }

        var statuses =
            sample.Status.Stacks == 0
                ? ActiveStatuses.Empty
                : ActiveStatuses.Empty.WithSlot(
                    0,
                    new StatusInstance(
                        Blessing,
                        new EntityKey(Items[0]),
                        0,
                        0,
                        sample.Status.Shield,
                        (byte)sample.Status.Stacks
                    )
                );

        var (level, experience, points, spent) = sample.Progress;
        Set(
            zone,
            handle,
            new ProgressionState(
                experience,
                level,
                points,
                spent,
                spent + 1,
                spent + 2,
                spent + 3,
                spent + 4,
                StatValues.Zero.With(0, sample.Stats.Luck).With(1, sample.Stats.Wit)
            )
        );
        Set(zone, handle, new VitalPools(sample.Vitals.Hp, sample.Vitals.Mp, 100, 30));
        var pools = zone.World.Read<CustomVitals>(handle);
        Set(
            zone,
            handle,
            pools.With(0, sample.Pools.Rage, pools.Maximum(0)).With(1, sample.Pools.Focus, pools.Maximum(1))
        );
        Set(zone, handle, bag);
        Set(zone, handle, worn);
        Set(zone, handle, hotbar);
        Set(zone, handle, statuses);
        Set(zone, handle, book);
        if (quests != default)
        {
            Assert.True(zone.World.Add(handle, quests));
        }

        if (sample.Reward > 0)
        {
            Assert.True(zone.World.Add(handle, new PendingLevelReward(sample.Reward, true, 3)));
        }

        var position = zone.World.Read<Position>(handle);
        Set(
            zone,
            handle,
            position with
            {
                World = new WorldPosition(3000 + level, 4000 + points),
                Facing = Direction.Left,
            }
        );
        var appearance = zone.World.Read<Appearance>(handle);
        Set(zone, handle, appearance with { Look = new(OnlineServerHarness.SecondLookId) });
    }

    private static void Set<T>(ZoneState zone, EntityHandle handle, T value)
        where T : unmanaged
    {
        using var write = zone.World.Write<T>(handle);
        write.Value = value;
    }

    // One comparable line per saved part, so a failure names the part that changed.
    private static string Read(ZoneState zone, EntityHandle handle)
    {
        var world = zone.World;
        var bag = world.Read<InventoryState>(handle);
        var worn = world.Read<EquipmentState>(handle);
        var hotbar = world.Read<HotbarState>(handle);
        var progression = world.Read<ProgressionState>(handle);
        var pools = world.Read<CustomVitals>(handle);
        var quests = world.Has<QuestLog>(handle) ? world.Read<QuestLog>(handle) : default;
        var reward = world.Has<PendingLevelReward>(handle) ? world.Read<PendingLevelReward>(handle) : default;
        var lines = new List<string>
        {
            world.Read<Position>(handle).ToString(),
            world.Read<PlayerProfile>(handle).ToString(),
            world.Read<Appearance>(handle).Look.ToString(),
            (progression with { CustomStats = default }).ToString(),
            "stats " + string.Join(',', progression.CustomStats.Values.ToArray()),
            world.Read<VitalPools>(handle).ToString(),
            "pools " + string.Join(',', pools.CurrentValues.ToArray()),
            "bag " + string.Join(';', bag.Slots.ToArray()),
            "worn " + string.Join(';', worn.Slots.ToArray()),
            "hotbar " + string.Join(';', hotbar.Slots.ToArray()),
            "quests " + string.Join(';', Enumerable.Range(0, QuestLog.Capacity).Select(slot => quests[slot])),
            "statuses "
                + string.Join(
                    ';',
                    world
                        .Read<ActiveStatuses>(handle)
                        .Slots.ToArray()
                        .Select(status => (status.StatusId, status.Caster, status.ShieldRemaining, status.Stacks))
                ),
            "spells " + string.Join(';', world.Read<Spellbook>(handle).Slots.ToArray()),
            reward.ToString(),
        };
        return string.Join('\n', lines);
    }

    internal static ContentSnapshot Content(params string[] stats)
    {
        var content = OnlineServerHarness.BuildContent();
        var definitions = content
            .Definitions.With(
                new DefinitionCatalog<StatDefinition>([
                    .. stats.Select(
                        (key, order) =>
                            new StatDefinition
                            {
                                Id = new(Guid.Parse($"20000000-0000-4000-8000-00000000000{order + 1}")),
                                Name = new LocalizationKey($"stat.{key}.name"),
                                Key = key,
                                SortOrder = order,
                            }
                    ),
                ])
            )
            .With(new DefinitionCatalog<VitalDefinition>([Vital("rage", 1), Vital("focus", 2)]))
            .With(
                new DefinitionCatalog<EquipmentSlotDefinition>([
                    new EquipmentSlotDefinition
                    {
                        Id = new(Guid.Parse("40000000-0000-4000-8000-000000000001")),
                        Name = new LocalizationKey("slot.ring.name"),
                        Key = "ring",
                        Copies = 2,
                    },
                ])
            )
            .With(
                new DefinitionCatalog<StatusDefinition>([
                    new StatusDefinition
                    {
                        Id = Blessing,
                        Name = new LocalizationKey("status.blessing.name"),
                        Key = "blessing",
                    },
                ])
            );
        return content.WithDefinitions(definitions);
    }

    private static VitalDefinition Vital(string key, int order) =>
        new()
        {
            Id = new(Guid.Parse($"50000000-0000-4000-8000-00000000000{order}")),
            Name = new LocalizationKey($"vital.{key}.name"),
            Key = key,
            SortOrder = order,
        };
}
