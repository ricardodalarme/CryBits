using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Rendering.Tests.Scenes;

namespace CryBits.Client.Tests;

/// <summary>A small shared content snapshot with one walkable map and a currency item.</summary>
internal static class ClientContentFixture
{
    public static readonly ContentRevision Revision = new(Guid.Parse("55555555-5555-5555-8555-555555555555"));
    public static readonly MapId Map = SceneFixture.MapId;
    public static readonly ContentId<ItemDefinition> Gold = new(Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"));
    public static readonly ContentId<ItemDefinition> Potion = new(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"));
    public static readonly ContentId<ItemDefinition> Sword = new(Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"));
    public static readonly ContentId<ShopDefinition> Shop = new(Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd"));

    public static ContentSnapshot Snapshot() =>
        new(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                new DefinitionCatalog<ItemDefinition>(
                [
                    new ItemDefinition
                    {
                        Id = Gold,
                        Name = new LocalizationKey("item.gold.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Currency,
                        Stackable = true,
                        MaxStack = 999,
                        Price = 0,
                    },
                ]),
                DefinitionCatalog<NpcDefinition>.Empty,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty),
            new MapCatalog([SceneFixture.Map(Map)]),
            AssetCatalog.Empty,
            GameRules.Default,
            Localization());

    public static ContentSnapshot ItemSnapshot() =>
        new(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                new DefinitionCatalog<ItemDefinition>(
                [
                    new ItemDefinition
                    {
                        Id = Gold,
                        Name = new LocalizationKey("item.gold.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Currency,
                        Stackable = true,
                        MaxStack = 999,
                        Price = 0,
                    },
                    new ItemDefinition
                    {
                        Id = Potion,
                        Name = new LocalizationKey("item.potion.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Consumable,
                        Stackable = true,
                        MaxStack = 20,
                        Price = 15,
                        PotionEffects = [new PotionEffect(VitalKind.Hp, 40, 0)],
                    },
                    new ItemDefinition
                    {
                        Id = Sword,
                        Name = new LocalizationKey("item.sword.name"),
                        Icon = AssetId.Empty,
                        Kind = ItemKind.Equipment,
                        EquipSlot = EquipmentSlot.Weapon,
                        Stackable = false,
                        MaxStack = 1,
                        Price = 60,
                        Modifiers = [new AttributeModifier(AttributeKind.Strength, 4)],
                    },
                ]),
                DefinitionCatalog<NpcDefinition>.Empty,
                new DefinitionCatalog<ShopDefinition>(
                [
                    new ShopDefinition
                    {
                        Id = Shop,
                        Name = new LocalizationKey("shop.fixture.name"),
                        Items = [new ShopItem(Potion, 15, 7), new ShopItem(Sword, 60, 30)],
                    },
                ]),
                DefinitionCatalog<TilesetDefinition>.Empty),
            new MapCatalog([SceneFixture.Map(Map)]),
            AssetCatalog.Empty,
            GameRules.Default,
            Localization());

    public static LocalizationSet Localization() =>
        new(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>.Empty
                        .Add(new LocalizationKey("map.fixture"), "Village")
                        .Add(new LocalizationKey("item.gold.name"), "Gold")
                        .Add(new LocalizationKey("item.potion.name"), "Potion")
                        .Add(new LocalizationKey("item.sword.name"), "Sword")
                        .Add(new LocalizationKey("shop.fixture.name"), "General Store"))),
            "en");
}
