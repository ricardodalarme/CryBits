using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using System.Text.Json.Nodes;

namespace CryBits.Content.Workspace.Folders;

/// <summary>Writes definitions in the shape the content compiler reads, with a fixed property order.</summary>
internal static class DefinitionJson
{
    /// <summary>Every definition of a set, keyed by document list name and identity.</summary>
    internal static Dictionary<(string List, Guid Id), JsonObject> All(DefinitionSet set)
    {
        var all = new Dictionary<(string, Guid), JsonObject>();
        foreach (var value in set.Classes.Items)
        {
            all.Add(("classes", value.Id.Value), Write(value));
        }

        foreach (var value in set.Items.Items)
        {
            all.Add(("items", value.Id.Value), Write(value));
        }

        foreach (var value in set.Npcs.Items)
        {
            all.Add(("npcs", value.Id.Value), Write(value));
        }

        foreach (var value in set.Shops.Items)
        {
            all.Add(("shops", value.Id.Value), Write(value));
        }

        foreach (var value in set.Tilesets.Items)
        {
            all.Add(("tilesets", value.Id.Value), Write(value));
        }

        return all;
    }

    private static JsonObject Head(Guid id, string name, string? description)
    {
        var json = new JsonObject { ["id"] = id.ToString("D"), ["name"] = name };
        Optional(json, "description", description);
        return json;
    }

    private static JsonObject Write(ClassDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["sprite"] = value.Sprite.Value.ToString("D");
        Optional(json, "femaleSprite", value.FemaleSprite?.Value.ToString("D"));
        json["allowedGenders"] = Name(value.AllowedGenders);
        json["baseStats"] = new JsonObject
        {
            ["strength"] = value.BaseStats.Strength,
            ["endurance"] = value.BaseStats.Endurance,
            ["intelligence"] = value.BaseStats.Intelligence,
            ["agility"] = value.BaseStats.Agility,
            ["will"] = value.BaseStats.Will,
        };
        json["baseVitals"] = new JsonObject
        {
            ["hp"] = value.BaseVitals.Hp,
            ["mp"] = value.BaseVitals.Mp,
            ["maxHp"] = value.BaseVitals.MaxHp,
            ["maxMp"] = value.BaseVitals.MaxMp,
        };
        json["startingItems"] = Array(value.StartingItems, static stack => new JsonObject
        {
            ["item"] = stack.Item.Value.ToString("D"),
            ["amount"] = stack.Amount,
        });
        json["startMap"] = value.StartMap.Value.ToString("D");
        json["startPosition"] = new JsonObject { ["x"] = value.StartPosition.X, ["y"] = value.StartPosition.Y };
        json["startDirection"] = Name(value.StartDirection);
        return json;
    }

    private static JsonObject Write(ItemDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["icon"] = value.Icon.Value.ToString("D");
        json["kind"] = Name(value.Kind);
        json["stackable"] = value.Stackable;
        json["maxStack"] = value.MaxStack;
        Optional(json, "equipSlot", value.EquipSlot is { } slot ? Name(slot) : null);
        Optional(json, "requiredClass", value.RequiredClass?.Value.ToString("D"));
        json["price"] = value.Price;
        json["potionExperience"] = value.PotionExperience;
        json["modifiers"] = Array(value.Modifiers, static modifier => new JsonObject
        {
            ["kind"] = Name(modifier.Kind),
            ["amount"] = modifier.Amount,
        });
        json["potionEffects"] = Array(value.PotionEffects, static effect => new JsonObject
        {
            ["vital"] = Name(effect.Vital),
            ["amount"] = effect.Amount,
            ["durationTicks"] = effect.DurationTicks,
        });
        return json;
    }

    private static JsonObject Write(NpcDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["sprite"] = value.Sprite.Value.ToString("D");
        json["behavior"] = Name(value.Behavior);
        json["stats"] = new JsonObject
        {
            ["strength"] = value.Stats.Strength,
            ["endurance"] = value.Stats.Endurance,
            ["intelligence"] = value.Stats.Intelligence,
            ["agility"] = value.Stats.Agility,
            ["will"] = value.Stats.Will,
        };
        json["vitals"] = new JsonObject
        {
            ["hp"] = value.Vitals.Hp,
            ["mp"] = value.Vitals.Mp,
            ["maxHp"] = value.Vitals.MaxHp,
            ["maxMp"] = value.Vitals.MaxMp,
        };
        json["aggroRangeTiles"] = value.AggroRangeTiles;
        json["movementSpeed"] = value.MovementSpeed;
        json["experienceReward"] = value.ExperienceReward;
        json["drops"] = Array(value.Drops, static drop => new JsonObject
        {
            ["item"] = drop.Item.Value.ToString("D"),
            ["chancePerMille"] = drop.ChancePerMille,
            ["minAmount"] = drop.MinAmount,
            ["maxAmount"] = drop.MaxAmount,
        });
        Optional(json, "dialogue", value.Dialogue?.Value);
        Optional(json, "shop", value.Shop?.Value.ToString("D"));
        json["respawnSeconds"] = value.RespawnSeconds;
        return json;
    }

    private static JsonObject Write(ShopDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["items"] = Array(value.Items, static item => new JsonObject
        {
            ["item"] = item.Item.Value.ToString("D"),
            ["buyPrice"] = item.BuyPrice,
            ["sellPrice"] = item.SellPrice,
        });
        return json;
    }

    private static JsonObject Write(TilesetDefinition value)
    {
        var json = Head(value.Id.Value, value.Name.Value, value.Description?.Value);
        json["texture"] = value.Texture.Value.ToString("D");
        json["tileWidth"] = value.TileWidth;
        json["tileHeight"] = value.TileHeight;
        json["tiles"] = Array(value.Tiles, static tile => new JsonObject
        {
            ["index"] = tile.Index,
            ["sourceX"] = tile.SourceX,
            ["sourceY"] = tile.SourceY,
            ["width"] = tile.Width,
            ["height"] = tile.Height,
            ["blocked"] = tile.Blocked,
            ["flags"] = Array(
                Enum.GetValues<TileFlags>().Where(flag => flag != TileFlags.None && tile.Flags.HasFlag(flag)),
                static flag => JsonValue.Create(Name(flag))),
        });
        return json;
    }

    private static JsonArray Array<T>(IEnumerable<T> values, Func<T, JsonNode> write) =>
        new([.. values.Select(write)]);

    private static void Optional(JsonObject json, string property, string? value)
    {
        if (value is not null)
        {
            json[property] = value;
        }
    }

    private static string Name<T>(T value)
        where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
