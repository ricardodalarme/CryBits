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

    public static LocalizationSet Localization() =>
        new(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>.Empty
                        .Add(new LocalizationKey("map.fixture"), "Village")
                        .Add(new LocalizationKey("item.gold.name"), "Gold"))),
            "en");
}
