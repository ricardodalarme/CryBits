using System.Reflection;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Server.Tests.Saving;

/// <summary>
/// One stored section of every saved component at every version it had. These texts are in players'
/// databases: a change that stops one loading needs a new version and an upgrade step, and a new sample.
/// </summary>
public sealed class StoredSaveTests
{
    private const string Content = "70000000-0000-4000-8000-000000000001";
    private static readonly Tick Now = new(1000);

    private static readonly Dictionary<(string Name, int Version), string> Stored = new()
    {
        [("rpg.progression", 1)] =
            /*lang=json,strict*/
            """{"experience":1234,"level":7,"statPoints":2,"strength":1,"endurance":2,"intelligence":3,"agility":4,"will":5,"stats":{"luck":11}}""",
        [("rpg.appearance", 1)] = $$"""{"look":"{{Content}}"}""",
        [("rpg.vitals", 1)] = /*lang=json,strict*/
            """{"hp":80,"mp":20,"maxHp":100,"maxMp":30}""",
        [("rpg.custom_vitals", 1)] = /*lang=json,strict*/
            """{"current":{"rage":5}}""",
        [("rpg.active_statuses", 1)] =
            $$"""{"statuses":[{"key":"blessing","caster":"{{Content}}","remaining":100,"shield":3,"stacks":2,"countsOffline":false}]}""",
        [("rpg.professions", 1)] = $$"""{"entries":[{"profession":{"value":"{{Content}}"},"experience":120}]}""",
        [("rpg.recipe_book", 1)] = $$"""{"entries":[{"value":"{{Content}}"}]}""",
        [("rpg.hotbar", 1)] = $$"""{"slots":[{},{"item":{"value":"{{Content}}"},"type":"Spell"}]}""",
        [("rpg.quest_log", 1)] =
            $$"""{"entries":[{"quest":{"value":"{{Content}}"},"kills0":1,"kills1":2,"kills2":3,"kills3":4,"done":true}]}""",
        [("rpg.spellbook", 1)] = $$"""{"slots":[{"spell":{"value":"{{Content}}"},"readyAtTick":45}]}""",
        [("rpg.profile", 1)] = /*lang=json,strict*/
            """{"about":"hi","hideLevel":true,"hideEquipment":false}""",
        [("rpg.level_reward", 1)] = /*lang=json,strict*/
            """{"level":3,"told":true,"rewarded":2}""",
        [("rpg.name_style", 1)] = /*lang=json,strict*/
            """{"title":"event.title","color":4294956800}""",
        [("rpg.death_place", 1)] = $$"""{"map":{"value":"{{Content}}"},"tile":{"x":4,"y":7},"hasPlace":true}""",
        [("rpg.respawn_place", 1)] = $$"""{"map":{"value":"{{Content}}"},"tile":{"x":7,"y":1},"hasPlace":true}""",
    };

    [Fact]
    public void Every_saved_component_has_a_stored_sample_of_every_version()
    {
        var declared = typeof(RpgShared)
            .Assembly.GetTypes()
            .Select(type => type.GetCustomAttribute<ComponentAttribute>())
            .Where(component => component is { Saved: true })
            .SelectMany(component =>
                Enumerable.Range(1, component!.Version).Select(version => (component.Name, version))
            )
            .Order()
            .ToArray();

        Assert.Equal(declared, Stored.Keys.Order());
    }

    [Fact]
    public void Every_stored_sample_loads()
    {
        var content = CharacterSaveRoundTripTests.Content("luck");
        var world = RpgWorld.Create();
        var handle = world.Create(new EntityKey(Guid.Parse(Content)));
        Assert.True(world.Add(handle, CustomVitalsRules.CreateFromContent(content, saved: null)));
        var scope = new SaveScope(content, Now);

        foreach (var ((name, version), data) in Stored)
        {
            Assert.True(
                world.Components.TryRestoreSaved(world, handle, in scope, new ModuleSaveSection(name, version, data)),
                $"{name} version {version} no longer loads"
            );
        }

        var item = Guid.Parse(Content);
        Assert.Equal(
            new ProgressionState(1234, 7, 2, 1, 2, 3, 4, 5, StatValues.Zero.With(0, 11)),
            world.Read<ProgressionState>(handle)
        );
        Assert.Equal(new ContentId<LookDefinition>(item), world.Read<Appearance>(handle).Look);
        Assert.Equal(new VitalPools(80, 20, 100, 30), world.Read<VitalPools>(handle));
        Assert.Equal(5, world.Read<CustomVitals>(handle).Current(0));

        var status = world.Read<ActiveStatuses>(handle).Slots[0];
        Assert.Equal((Now.Value + 100, 3, (byte)2), (status.ExpiresAtTick, status.ShieldRemaining, status.Stacks));
        Assert.Equal(new HotbarSlot(new(item), SlotType.Spell), world.Read<HotbarState>(handle).Slots[1]);
        Assert.Equal(new QuestEntry(new(item), 1, 2, 3, 4, true), world.Read<QuestLog>(handle)[0]);
        Assert.Equal(new SpellSlot(new(item), new Tick(Now.Value + 45)), world.Read<Spellbook>(handle).Slots[0]);
        Assert.Equal(new PendingLevelReward(3, true, 2), world.Read<PendingLevelReward>(handle));
        Assert.True(world.Read<RecipeBook>(handle).Knows(new(item)));
        Assert.Equal(
            new NameStyle(Core.Collections.FixedString64.From("event.title"), 4294956800u),
            world.Read<NameStyle>(handle)
        );
        Assert.Equal(
            new Gameplay.Shared.Death.DeathLocation(new MapId(item), new Core.Math.TilePosition(4, 7), true),
            world.Read<Gameplay.Shared.Death.DeathLocation>(handle)
        );
        Assert.Equal(
            new Gameplay.Shared.Death.RespawnLocation(new MapId(item), new Core.Math.TilePosition(7, 1), true),
            world.Read<Gameplay.Shared.Death.RespawnLocation>(handle)
        );
    }
}
