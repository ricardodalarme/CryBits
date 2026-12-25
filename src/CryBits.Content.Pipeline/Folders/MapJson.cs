using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>
/// Writes a map in its source layout: one line per row of tiles, so painting a tile changes one line.
/// </summary>
internal static class MapJson
{
    private const int Width = TileGeometry.ChunkSizeInTiles;

    internal static byte[] Write(MapContent map)
    {
        var definition = map.Definition;
        // Only the outer brace comes off: the last property may itself be an object.
        var head = Encoding.UTF8.GetString(ProjectFolder.Serialize(Head(definition))).TrimEnd('\n')[..^1].TrimEnd('\n');
        var chunks = map.Chunks.Values
            .OrderBy(static chunk => chunk.Coord.X)
            .ThenBy(static chunk => chunk.Coord.Y)
            .Select(chunk => Chunk(definition, chunk))
            .ToArray();
        var body = chunks.Length == 0 ? "[]" : $"[\n{string.Join(",\n", chunks)}\n  ]";
        return Encoding.UTF8.GetBytes($"{head},\n  \"chunks\": {body}\n}}\n");
    }

    private static JsonObject Head(MapDefinition map)
    {
        var environment = new JsonObject
        {
            ["darkness"] = map.Environment.Darkness,
        };
        if (map.Environment.Weather is { } weather)
        {
            environment["weather"] = weather.Value.ToString("D");
        }

        if (map.Environment.WeatherChance != 100)
        {
            environment["weatherChance"] = map.Environment.WeatherChance;
        }

        if (map.Environment.FogOpacity != MapEnvironment.DefaultFogOpacity)
        {
            environment["fogOpacity"] = map.Environment.FogOpacity;
        }

        if (map.Environment.Indoors)
        {
            environment["indoors"] = true;
        }

        if (map.Environment.AmbientSound is { } ambient)
        {
            environment["ambientSound"] = ambient.Value.ToString("D");
        }

        if (map.Environment.StepSound is { } step)
        {
            environment["stepSound"] = step.Value.ToString("D");
        }
        if (map.Environment.Music is { } music)
        {
            environment["music"] = music.Value.ToString("D");
        }

        if (map.Environment.FogTexture is { } fog)
        {
            environment["fogTexture"] = fog.Value.ToString("D");
        }

        var head = new JsonObject
        {
            ["id"] = map.Id.Value.ToString("D"),
            ["zone"] = map.Zone.Value.ToString("D"),
            ["name"] = map.Name.Value,
            ["bounds"] = new JsonObject
            {
                ["x"] = map.Bounds.X,
                ["y"] = map.Bounds.Y,
                ["width"] = map.Bounds.Width,
                ["height"] = map.Bounds.Height,
            },
            ["environment"] = environment,
            ["assetPalette"] = new JsonArray(
                [.. map.AssetPalette.Select(static asset => JsonValue.Create(asset.Value.ToString("D")))]),
            ["spawns"] = new JsonArray([.. map.Spawns.Select(Spawn)]),
            ["npcs"] = new JsonArray([.. map.Npcs.Select(static npc =>
            {
                var json = new JsonObject
                {
                    ["npc"] = npc.Npc.Value.ToString("D"),
                    ["position"] = PositionWithWorld(npc.Position, npc.World),
                };
                if (npc.RespawnSeconds != NpcPlacement.InheritedRespawnSeconds)
                {
                    json["respawnSeconds"] = npc.RespawnSeconds;
                }

                if (npc.NightPosition is { } night)
                {
                    json["nightPosition"] = Position(night);
                }

                if (npc.Radius != 0)
                {
                    json["radius"] = npc.Radius;
                }

                if (npc.Count != 1)
                {
                    json["count"] = npc.Count;
                }

                if (npc.NightCount is { } nightCount)
                {
                    json["nightCount"] = nightCount;
                }

                if (npc.Weight != 1)
                {
                    json["weight"] = npc.Weight;
                }

                if (!npc.Others.IsDefaultOrEmpty)
                {
                    json["others"] = new JsonArray([.. npc.Others.Select(static other => (JsonNode)new JsonObject
                    {
                        ["npc"] = other.Npc.Value.ToString("D"),
                        ["weight"] = other.Weight,
                    })]);
                }

                return (JsonNode)json;
            })]),
            ["warps"] = new JsonArray([.. map.Warps.Select(static warp =>
            {
                var json = new JsonObject
                {
                    ["from"] = Position(warp.From),
                    ["target"] = Target(warp.Target),
                };
                if (!warp.Conditions.IsDefaultOrEmpty)
                {
                    json["conditions"] = ConditionJson.WriteArray(warp.Conditions);
                }

                return (JsonNode)json;
            })]),
            ["revision"] = map.Revision,
        };
        if (map.FightRule != MapFightRule.Game)
        {
            head["fightRule"] = Name(map.FightRule);
        }

        if (map.Copy != default)
        {
            var copy = new JsonObject { ["kind"] = Name(map.Copy.Kind) };
            if (map.Copy.ResetSeconds is { } seconds)
            {
                copy["resetSeconds"] = seconds;
            }

            head["copies"] = copy;
        }

        if (map.Death != default)
        {
            var death = new JsonObject();
            if (map.Death.ExperiencePercent is { } percent)
            {
                death["experiencePercent"] = percent;
            }

            if (map.Death.Respawn is { } respawn)
            {
                death["respawn"] = Target(respawn);
            }

            head["death"] = death;
        }

        if (map.Minimap != default)
        {
            var minimap = new JsonObject();
            if (!map.Minimap.Enabled)
            {
                minimap["enabled"] = false;
            }

            if (map.Minimap.Picture is { } picture)
            {
                minimap["picture"] = picture.Value.ToString("D");
            }

            if (!map.Minimap.Fog)
            {
                minimap["fog"] = false;
            }

            head["minimap"] = minimap;
        }

        if (!map.Events.IsEmpty)
        {
            head["events"] = new JsonArray([.. map.Events.Select(static placement =>
            {
                var json = new JsonObject
                {
                    ["key"] = placement.Key.ToString("D"),
                    ["event"] = placement.Event.Value.ToString("D"),
                    ["position"] = Position(placement.Position),
                };
                if (placement.Width != 1 || placement.Height != 1)
                {
                    json["width"] = placement.Width;
                    json["height"] = placement.Height;
                }

                return (JsonNode)json;
            })]);
        }

        if (!map.Areas.IsEmpty)
        {
            head["areas"] = new JsonArray([.. map.Areas.Select(Area)]);
        }

        return head;
    }

    private static JsonNode Spawn(SpawnPoint spawn) => new JsonObject
    {
        ["id"] = spawn.Id,
        ["position"] = Position(spawn.Position),
        ["facing"] = Name(spawn.Facing),
        ["kind"] = Name(spawn.Kind),
    };

    private static JsonNode Area(MapArea area)
    {
        var json = new JsonObject
        {
            ["id"] = area.Id,
            ["kind"] = Name(area.Kind),
            ["rect"] = new JsonObject
            {
                ["x"] = area.Rect.X,
                ["y"] = area.Rect.Y,
                ["width"] = area.Rect.Width,
                ["height"] = area.Rect.Height,
            },
        };
        if (area.Name is { } name)
        {
            json["name"] = name;
        }

        if (area.Trigger is { } trigger)
        {
            json["trigger"] = trigger;
        }

        if (area.Warp is { } warp)
        {
            json["warp"] = Target(warp);
        }

        if (!area.Conditions.IsDefaultOrEmpty)
        {
            json["conditions"] = ConditionJson.WriteArray(area.Conditions);
        }

        return json;
    }

    private static JsonObject Position(TilePosition position) => new() { ["x"] = position.X, ["y"] = position.Y };

    private static JsonObject PositionWithWorld(TilePosition position, WorldPosition? world)
    {
        var json = Position(position);
        if (world is { } exact)
        {
            json["worldX"] = exact.X;
            json["worldY"] = exact.Y;
        }

        return json;
    }

    private static JsonObject Target(WarpTarget target) => new()
    {
        ["map"] = target.Map.Value.ToString("D"),
        ["position"] = Position(target.Position),
        ["facing"] = Name(target.Facing),
    };

    private static string Chunk(MapDefinition map, MapChunk chunk)
    {
        var parts = new List<string>
        {
            Invariant($"      \"x\": {chunk.Coord.X}"),
            Invariant($"      \"y\": {chunk.Coord.Y}"),
        };
        Layer(parts, "ground", chunk.Ground);
        Layer(parts, "fringe", chunk.Fringe);

        var blocked = new List<(int X, int Y)>();
        for (var index = 0; index < TileLayer.Length; index++)
        {
            if (chunk.Collision.IsBlocked(index % Width, index / Width))
            {
                blocked.Add((index % Width, index / Width));
            }
        }

        if (blocked.Count > 0)
        {
            // One line per tile row, so blocking a tile changes one line.
            var rows = blocked.GroupBy(static tile => tile.Y)
                .Select(static row => "          " + string.Join(", ", row.Select(static tile => Invariant($"{{ \"x\": {tile.X}, \"y\": {tile.Y} }}"))));
            parts.Add($"      \"collision\": {{\n        \"blocked\": [\n{string.Join(",\n", rows)}\n        ]\n      }}");
        }

        var attributes = Attributes(map, chunk);
        if (attributes.Count > 0)
        {
            var rows = attributes.Select(static attribute => "        " + attribute.ToJsonString());
            parts.Add($"      \"attributes\": [\n{string.Join(",\n", rows)}\n      ]");
        }

        return $"    {{\n{string.Join(",\n", parts)}\n    }}";
    }

    private static void Layer(List<string> parts, string name, TileLayer layer)
    {
        if (layer.IsEmpty)
        {
            return;
        }

        var arrays = new List<string>
        {
            Array("assetIndex", layer.AssetIndex.Select(static value => value.ToString(CultureInfo.InvariantCulture))),
            Array("sourceX", layer.SourceX.Select(static value => value.ToString(CultureInfo.InvariantCulture))),
            Array("sourceY", layer.SourceY.Select(static value => value.ToString(CultureInfo.InvariantCulture))),
        };
        if (layer.Flags.Any(static flag => flag != TileFlags.None))
        {
            arrays.Add(Array("flags", layer.Flags.Select(static flag => $"\"{Name(flag)}\"")));
        }

        parts.Add($"      \"{name}\": {{\n{string.Join(",\n", arrays)}\n      }}");
    }

    private static string Array(string name, IEnumerable<string> values)
    {
        var rows = values.Chunk(Width).Select(static row => "          " + string.Join(", ", row));
        return $"        \"{name}\": [\n{string.Join(",\n", rows)}\n        ]";
    }

    /// <summary>
    /// The compiler copies spawns, NPC placements and warps onto their tiles. Only what a tile says
    /// beyond those copies belongs in the file.
    /// </summary>
    private static List<JsonObject> Attributes(MapDefinition map, MapChunk chunk)
    {
        var spawns = new Dictionary<int, SpawnPoint>();
        foreach (var spawn in map.Spawns.Where(spawn => TileGeometry.ChunkOf(spawn.Position) == chunk.Coord))
        {
            spawns[TileGeometry.LocalIndex(spawn.Position)] = spawn;
        }

        foreach (var npc in map.Npcs.Where(npc => TileGeometry.ChunkOf(npc.Position) == chunk.Coord))
        {
            spawns[TileGeometry.LocalIndex(npc.Position)] = new SpawnPoint(0, npc.Position, Direction.Down, SpawnKind.Npc);
        }

        var warps = new Dictionary<int, WarpTarget>();
        foreach (var warp in map.Warps.Where(warp => TileGeometry.ChunkOf(warp.From) == chunk.Coord))
        {
            warps[TileGeometry.LocalIndex(warp.From)] = warp.Target;
        }

        var written = new List<JsonObject>();
        foreach (var (index, attribute) in chunk.Attributes.OrderBy(static pair => pair.Key))
        {
            var json = new JsonObject { ["x"] = index % Width, ["y"] = index / Width };
            if (attribute.Blocked)
            {
                json["blocked"] = true;
            }

            if (attribute.Light != 0)
            {
                json["light"] = attribute.Light;
                if (attribute.LightColor is { } color)
                {
                    json["lightColor"] = new JsonObject
                    {
                        ["r"] = color.R,
                        ["g"] = color.G,
                        ["b"] = color.B,
                        ["a"] = color.A,
                    };
                }

                if (attribute.LightFlickers)
                {
                    json["lightFlickers"] = true;
                }
            }

            if (attribute.Trigger is { } trigger)
            {
                json["trigger"] = trigger;
            }

            if (attribute.Warp is { } warp && !(warps.TryGetValue(index, out var copiedWarp) && copiedWarp == warp))
            {
                json["warp"] = Target(warp);
            }

            if (attribute.Spawn is { } spawn && !(spawns.TryGetValue(index, out var copiedSpawn) && copiedSpawn == spawn))
            {
                json["spawn"] = Spawn(spawn);
            }

            if (json.Count > 2)
            {
                written.Add(json);
            }
        }

        return written;
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static string Name<T>(T value)
        where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
