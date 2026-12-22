using System.Collections.Immutable;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;

namespace CryBits.Content.Pipeline.Workspace.Serialization;

/// <summary>
/// Serializes and replays the edit log of a persisted workspace draft.
/// </summary>
/// <remarks>
/// <para>
/// The log is an ordered, discriminated list of the typed <see cref="WorkspaceEdit"/> records the
/// workspace exposes. Persisting the edits instead of a materialized draft keeps a draft proportional
/// to what the editor changed and makes a replay against the immutable base revision deterministic.
/// </para>
/// <para>
/// A payload that a newer client wrote and this build cannot read fails with
/// <see cref="WorkspaceEditErrors.InvalidEditLog"/> rather than being silently skipped.
/// </para>
/// </remarks>
public static class WorkspaceEditCodec
{
    /// <summary>Serializes an edit log.</summary>
    /// <param name="edits">The edits in application order.</param>
    /// <returns>The canonical JSON array.</returns>
    /// <exception cref="NotSupportedException">An edit type is not part of the log format.</exception>
    public static string Serialize(IEnumerable<WorkspaceEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);

        var records = new List<EditEnvelope>();
        foreach (var edit in edits)
        {
            records.Add(ToEnvelope(edit));
        }

        return JsonSerializer.Serialize(records, ContentJson.Options);
    }

    /// <summary>Reads one edit from its message kind and payload.</summary>
    /// <param name="kind">The edit kind.</param>
    /// <param name="payloadJson">The payload JSON object.</param>
    /// <returns>The typed edit, or a stable failure.</returns>
    public static Result<WorkspaceEdit> Deserialize(string kind, string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            return Result<WorkspaceEdit>.Fail(
                new Error(WorkspaceEditErrors.InvalidEditPayload, "An edit message requires a kind."));
        }

        try
        {
            var payload = JsonSerializer.Deserialize<JsonElement>(payloadJson, ContentJson.Options);
            return Result<WorkspaceEdit>.Ok(FromEnvelope(new EditEnvelope(kind, payload)));
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return Result<WorkspaceEdit>.Fail(
                new Error(WorkspaceEditErrors.InvalidEditPayload, "The edit payload is invalid: " + exception.Message));
        }
    }

    /// <summary>Serializes a single edit.</summary>
    /// <param name="edit">The edit.</param>
    /// <returns>The canonical JSON object.</returns>
    public static string Serialize(WorkspaceEdit edit) =>
        JsonSerializer.Serialize(ToEnvelope(edit), ContentJson.Options);

    /// <summary>Serializes one edit into the kind and payload a transport message carries.</summary>
    /// <param name="edit">The edit.</param>
    /// <returns>The stable kind and the raw payload JSON.</returns>
    public static (string Kind, string PayloadJson) SerializeMessage(WorkspaceEdit edit)
    {
        var envelope = ToEnvelope(edit);
        return (envelope.Kind, envelope.Payload.GetRawText());
    }

    /// <summary>Reads and validates an edit log.</summary>
    /// <param name="json">The JSON array.</param>
    /// <returns>The typed edits, or a stable failure.</returns>
    public static Result<ImmutableArray<WorkspaceEdit>> Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<ImmutableArray<WorkspaceEdit>>.Ok([]);
        }

        try
        {
            var records = JsonSerializer.Deserialize<List<EditEnvelope>>(json, ContentJson.Options) ?? [];
            var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(records.Count);
            foreach (var record in records)
            {
                edits.Add(FromEnvelope(record));
            }

            return Result<ImmutableArray<WorkspaceEdit>>.Ok(edits.MoveToImmutable());
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return Result<ImmutableArray<WorkspaceEdit>>.Fail(
                new Error(WorkspaceEditErrors.InvalidEditLog, "The persisted edit log cannot be replayed: " + exception.Message));
        }
    }

    private static EditEnvelope ToEnvelope(WorkspaceEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);

        return edit switch
        {
            SetRuleEdit rules => Envelope("rules.set", GameRulesPayload.From(rules.Rules)),
            SetLocalizationEdit localization => Envelope(
                "localization.set",
                new LocalizationPayload(localization.Locale, localization.Key.Value, localization.Value)),
            SetUiDocumentEdit ui => Envelope(
                "ui.set",
                new UiPayload(ui.Id.Value, Convert.ToBase64String(ui.Document.Payload.AsSpan()))),
            AddChunkEdit addChunk => Envelope(
                "chunk.add",
                new ChunkPayload(addChunk.MapId.Value, ChunkDto.From(addChunk.Chunk))),
            RemoveChunkEdit removeChunk => Envelope(
                "chunk.remove",
                new ChunkRefPayload(removeChunk.MapId.Value, removeChunk.ChunkCoord.X, removeChunk.ChunkCoord.Y)),
            AddNpcPlacementEdit addNpc => Envelope("map.npc.add", addNpc),
            RemoveNpcPlacementEdit removeNpc => Envelope("map.npc.remove", removeNpc),
            AddSpawnEdit addSpawn => Envelope("map.spawn.add", addSpawn),
            RemoveSpawnEdit removeSpawn => Envelope("map.spawn.remove", removeSpawn),
            AddWarpEdit addWarp => Envelope("map.warp.add", addWarp),
            RemoveWarpEdit removeWarp => Envelope("map.warp.remove", removeWarp),
            SetTileEdit tile => Envelope("chunk.tile.set", tile),
            SetCollisionEdit collision => Envelope("chunk.collision.set", collision),
            SetTileAttributeEdit attribute => Envelope("chunk.attribute.set", attribute),
            _ => DefinitionEnvelope(edit),
        };
    }

    private static EditEnvelope DefinitionEnvelope(WorkspaceEdit edit)
    {
        var type = edit.GetType();
        if (!type.IsGenericType)
        {
            throw new NotSupportedException($"The edit type '{type.Name}' is not part of the workspace log format.");
        }

        var definition = type.GetGenericTypeDefinition();
        var argument = type.GetGenericArguments()[0];
        var kind = argument switch
        {
            var candidate when candidate == typeof(ClassDefinition) => DefinitionKind.Class,
            var candidate when candidate == typeof(ItemDefinition) => DefinitionKind.Item,
            var candidate when candidate == typeof(NpcDefinition) => DefinitionKind.Npc,
            var candidate when candidate == typeof(ShopDefinition) => DefinitionKind.Shop,
            var candidate when candidate == typeof(TilesetDefinition) => DefinitionKind.Tileset,
            _ => DefinitionKind.None,
        };
        if (kind == DefinitionKind.None)
        {
            throw new NotSupportedException($"The edit type '{type.Name}' is not part of the workspace log format.");
        }

        if (definition == typeof(AddDefinitionEdit<>))
        {
            var value = type.GetProperty("Definition")!.GetValue(edit)!;
            return new EditEnvelope(
                "definition.add",
                JsonSerializer.SerializeToElement(
                    new DefinitionPayload(kind.ToString(), Guid.Empty, JsonSerializer.SerializeToElement(value, argument, ContentJson.Options)),
                    ContentJson.Options));
        }

        if (definition == typeof(UpdateDefinitionEdit<>))
        {
            var idValue = type.GetProperty("Id")!.GetValue(edit)!;
            var id = (Guid)idValue.GetType().GetProperty("Value")!.GetValue(idValue)!;
            var value = type.GetProperty("Definition")!.GetValue(edit)!;
            return new EditEnvelope(
                "definition.update",
                JsonSerializer.SerializeToElement(
                    new DefinitionPayload(kind.ToString(), id, JsonSerializer.SerializeToElement(value, argument, ContentJson.Options)),
                    ContentJson.Options));
        }

        if (definition == typeof(RemoveDefinitionEdit<>))
        {
            var idValue = type.GetProperty("Id")!.GetValue(edit)!;
            var id = (Guid)idValue.GetType().GetProperty("Value")!.GetValue(idValue)!;
            return Envelope("definition.remove", new DefinitionRefPayload(kind.ToString(), id));
        }

        throw new NotSupportedException($"The edit type '{type.Name}' is not part of the workspace log format.");
    }

    private static WorkspaceEdit FromEnvelope(EditEnvelope record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return record.Kind switch
        {
            "rules.set" => new SetRuleEdit(Payload<GameRulesPayload>(record).ToRules()),
            "localization.set" => Localization(record),
            "ui.set" => Ui(record),
            "chunk.add" => AddChunk(record),
            "chunk.remove" => RemoveChunk(record),
            "map.npc.add" => Payload<AddNpcPlacementEdit>(record),
            "map.npc.remove" => Payload<RemoveNpcPlacementEdit>(record),
            "map.spawn.add" => Payload<AddSpawnEdit>(record),
            "map.spawn.remove" => Payload<RemoveSpawnEdit>(record),
            "map.warp.add" => Payload<AddWarpEdit>(record),
            "map.warp.remove" => Payload<RemoveWarpEdit>(record),
            "chunk.tile.set" => Payload<SetTileEdit>(record),
            "chunk.collision.set" => Payload<SetCollisionEdit>(record),
            "chunk.attribute.set" => Payload<SetTileAttributeEdit>(record),
            "definition.add" => AddDefinition(record),
            "definition.update" => UpdateDefinition(record),
            "definition.remove" => RemoveDefinition(record),
            _ => throw new ArgumentException($"The edit kind '{record.Kind}' is not supported."),
        };
    }

    private static SetLocalizationEdit Localization(EditEnvelope record)
    {
        var payload = Payload<LocalizationPayload>(record);
        return new SetLocalizationEdit(
            payload.Locale,
            new CryBits.Content.Localization.LocalizationKey(payload.Key),
            payload.Value);
    }

    private static SetUiDocumentEdit Ui(EditEnvelope record)
    {
        var payload = Payload<UiPayload>(record);
        return new SetUiDocumentEdit(
            new UiDocumentId(payload.Id),
            new UiDocument(new UiDocumentId(payload.Id), ImmutableArray.Create(Convert.FromBase64String(payload.Payload))));
    }

    private static AddChunkEdit AddChunk(EditEnvelope record)
    {
        var payload = Payload<ChunkPayload>(record);
        return new AddChunkEdit(new MapId(payload.MapId), payload.Chunk.ToChunk());
    }

    private static RemoveChunkEdit RemoveChunk(EditEnvelope record)
    {
        var payload = Payload<ChunkRefPayload>(record);
        return new RemoveChunkEdit(new MapId(payload.MapId), new ChunkCoord(payload.X, payload.Y));
    }

    private static WorkspaceEdit AddDefinition(EditEnvelope record)
    {
        var payload = Payload<DefinitionPayload>(record);
        var kind = Enum.Parse<DefinitionKind>(payload.Kind, ignoreCase: false);
        var json = payload.Value.GetRawText();
        return kind switch
        {
            DefinitionKind.Class => new AddDefinitionEdit<ClassDefinition>(ReadDefinition<ClassDefinition>(json)),
            DefinitionKind.Item => new AddDefinitionEdit<ItemDefinition>(ReadDefinition<ItemDefinition>(json)),
            DefinitionKind.Npc => new AddDefinitionEdit<NpcDefinition>(ReadDefinition<NpcDefinition>(json)),
            DefinitionKind.Shop => new AddDefinitionEdit<ShopDefinition>(ReadDefinition<ShopDefinition>(json)),
            DefinitionKind.Tileset => new AddDefinitionEdit<TilesetDefinition>(ReadDefinition<TilesetDefinition>(json)),
            _ => throw new ArgumentException($"The definition kind '{payload.Kind}' is not supported."),
        };
    }

    private static WorkspaceEdit UpdateDefinition(EditEnvelope record)
    {
        var payload = Payload<DefinitionPayload>(record);
        var kind = Enum.Parse<DefinitionKind>(payload.Kind, ignoreCase: false);
        var json = payload.Value.GetRawText();
        return kind switch
        {
            DefinitionKind.Class => new UpdateDefinitionEdit<ClassDefinition>(
                new ContentId<ClassDefinition>(payload.Id),
                ReadDefinition<ClassDefinition>(json)),
            DefinitionKind.Item => new UpdateDefinitionEdit<ItemDefinition>(
                new ContentId<ItemDefinition>(payload.Id),
                ReadDefinition<ItemDefinition>(json)),
            DefinitionKind.Npc => new UpdateDefinitionEdit<NpcDefinition>(
                new ContentId<NpcDefinition>(payload.Id),
                ReadDefinition<NpcDefinition>(json)),
            DefinitionKind.Shop => new UpdateDefinitionEdit<ShopDefinition>(
                new ContentId<ShopDefinition>(payload.Id),
                ReadDefinition<ShopDefinition>(json)),
            DefinitionKind.Tileset => new UpdateDefinitionEdit<TilesetDefinition>(
                new ContentId<TilesetDefinition>(payload.Id),
                ReadDefinition<TilesetDefinition>(json)),
            _ => throw new ArgumentException($"The definition kind '{payload.Kind}' is not supported."),
        };
    }

    private static WorkspaceEdit RemoveDefinition(EditEnvelope record)
    {
        var payload = Payload<DefinitionRefPayload>(record);
        var kind = Enum.Parse<DefinitionKind>(payload.Kind, ignoreCase: false);
        return kind switch
        {
            DefinitionKind.Class => new RemoveDefinitionEdit<ClassDefinition>(new ContentId<ClassDefinition>(payload.Id)),
            DefinitionKind.Item => new RemoveDefinitionEdit<ItemDefinition>(new ContentId<ItemDefinition>(payload.Id)),
            DefinitionKind.Npc => new RemoveDefinitionEdit<NpcDefinition>(new ContentId<NpcDefinition>(payload.Id)),
            DefinitionKind.Shop => new RemoveDefinitionEdit<ShopDefinition>(new ContentId<ShopDefinition>(payload.Id)),
            DefinitionKind.Tileset => new RemoveDefinitionEdit<TilesetDefinition>(new ContentId<TilesetDefinition>(payload.Id)),
            _ => throw new ArgumentException($"The definition kind '{payload.Kind}' is not supported."),
        };
    }

    private static T ReadDefinition<T>(string json) =>
        ContentJson.Deserialize<T>(json);

    private static T Payload<T>(EditEnvelope record) =>
        record.Payload.Deserialize<T>(ContentJson.Options)
        ?? throw new JsonException($"The '{record.Kind}' edit payload is null.");

    private static EditEnvelope Envelope<T>(string kind, T payload) =>
        new(kind, JsonSerializer.SerializeToElement(payload, ContentJson.Options));

    private sealed record EditEnvelope(
        [property: System.Text.Json.Serialization.JsonPropertyName("kind")] string Kind,
        [property: System.Text.Json.Serialization.JsonPropertyName("payload")] JsonElement Payload);

    private sealed record LocalizationPayload(string Locale, string Key, string? Value);

    private sealed record UiPayload(Guid Id, string Payload);

    private sealed record DefinitionPayload(string Kind, Guid Id, JsonElement Value);

    private sealed record DefinitionRefPayload(string Kind, Guid Id);

    private sealed record ChunkRefPayload(Guid MapId, int X, int Y);

    private sealed record ChunkPayload(Guid MapId, ChunkDto Chunk);

    /// <summary>The serializable form of one map chunk.</summary>
    private sealed record ChunkDto(
        int X,
        int Y,
        int Revision,
        string Hash,
        LayerDto Ground,
        LayerDto Fringe,
        PositionDto[] Blocked,
        Dictionary<int, TileAttributeDto> Attributes)
    {
        internal static ChunkDto From(MapChunk chunk)
        {
            var blocked = new List<PositionDto>();
            for (var y = 0; y < ChunkCoord.SizeInTiles; y++)
            {
                for (var x = 0; x < ChunkCoord.SizeInTiles; x++)
                {
                    if (chunk.Collision.IsBlocked(x, y))
                    {
                        blocked.Add(new PositionDto(x, y));
                    }
                }
            }

            var attributes = new Dictionary<int, TileAttributeDto>(chunk.AttributeKeys.Length);
            foreach (var pair in chunk.SortedAttributes)
            {
                attributes[pair.Key] = new TileAttributeDto(
                    pair.Value.Blocked,
                    pair.Value.Warp is { } warp
                        ? new WarpDto(warp.Map.Value, warp.Position.X, warp.Position.Y, (byte)warp.Facing)
                        : null,
                    pair.Value.Spawn is { } spawn
                        ? new SpawnDto(spawn.Id, spawn.Position.X, spawn.Position.Y, (byte)spawn.Facing, (byte)spawn.Kind)
                        : null,
                    pair.Value.Light,
                    pair.Value.Trigger);
            }

            return new ChunkDto(
                chunk.Coord.X,
                chunk.Coord.Y,
                chunk.Revision,
                chunk.Hash.ToHex(),
                LayerDto.From(chunk.Ground),
                LayerDto.From(chunk.Fringe),
                [.. blocked],
                attributes);
        }

        internal MapChunk ToChunk()
        {
            var collision = CollisionMask.Empty;
            foreach (var blocked in Blocked)
            {
                collision = collision.WithBlocked(blocked.X, blocked.Y, true);
            }

            var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
            foreach (var pair in Attributes)
            {
                attributes[pair.Key] = pair.Value.ToAttribute();
            }

            return new MapChunk(
                new ChunkCoord(X, Y),
                Revision,
                CryBits.Core.Hashing.ContentHash.Parse(Hash),
                Ground.ToLayer(),
                Fringe.ToLayer(),
                collision,
                attributes.ToImmutable());
        }
    }

    private sealed record LayerDto(ushort[] AssetIndex, ushort[] SourceX, ushort[] SourceY, byte[] Flags)
    {
        internal static LayerDto From(TileLayer layer)
        {
            var flags = new byte[layer.Flags.Length];
            for (var i = 0; i < flags.Length; i++)
            {
                flags[i] = (byte)layer.Flags[i];
            }

            return new LayerDto(
                [.. layer.AssetIndex],
                [.. layer.SourceX],
                [.. layer.SourceY],
                flags);
        }

        internal TileLayer ToLayer()
        {
            if (AssetIndex.Length == 0)
            {
                return TileLayer.Empty;
            }

            var flags = new TileFlags[Flags.Length];
            for (var i = 0; i < flags.Length; i++)
            {
                flags[i] = (TileFlags)Flags[i];
            }

            return new TileLayer(
                ImmutableArray.Create(AssetIndex),
                ImmutableArray.Create(SourceX),
                ImmutableArray.Create(SourceY),
                ImmutableArray.Create(flags));
        }
    }

    private sealed record PositionDto(int X, int Y);

    private sealed record WarpDto(Guid Map, int X, int Y, byte Facing);

    private sealed record SpawnDto(int Id, int X, int Y, byte Facing, byte Kind);

    private sealed record TileAttributeDto(
        bool Blocked,
        WarpDto? Warp,
        SpawnDto? Spawn,
        int Light,
        string? Trigger)
    {
        internal TileAttribute ToAttribute() =>
            new()
            {
                Blocked = Blocked,
                Warp = Warp is { } warp
                    ? new WarpTarget(new MapId(warp.Map), new TilePosition(warp.X, warp.Y), (Direction)warp.Facing)
                    : null,
                Spawn = Spawn is { } spawn
                    ? new SpawnPoint(spawn.Id, new TilePosition(spawn.X, spawn.Y), (Direction)spawn.Facing, (SpawnKind)spawn.Kind)
                    : null,
                Light = Light,
                Trigger = Trigger,
            };
    }
}
