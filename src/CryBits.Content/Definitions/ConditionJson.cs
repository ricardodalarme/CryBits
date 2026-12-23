using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// Deterministic JSON serializer and deserializer for <see cref="Condition"/> trees.
/// </summary>
public static class ConditionJson
{
    /// <summary>Serializes a list of conditions to a JSON string (empty string when empty).</summary>
    public static string SerializeList(ImmutableArray<Condition> conditions)
    {
        if (conditions.IsDefaultOrEmpty)
        {
            return string.Empty;
        }

        var array = new JsonArray();
        foreach (var condition in conditions)
        {
            array.Add(WriteNode(condition));
        }

        return array.ToJsonString();
    }

    /// <summary>Serializes a list of conditions into a <see cref="JsonArray"/>.</summary>
    public static JsonArray WriteArray(ImmutableArray<Condition> conditions)
    {
        var array = new JsonArray();
        if (!conditions.IsDefaultOrEmpty)
        {
            foreach (var condition in conditions)
            {
                array.Add(WriteNode(condition));
            }
        }

        return array;
    }

    /// <summary>Serializes one condition to a <see cref="JsonObject"/>.</summary>
    public static JsonObject WriteNode(Condition condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        var obj = new JsonObject { ["type"] = condition.Type };

        switch (condition)
        {
            case LevelCondition c:
                obj["value"] = c.Value;
                obj["operator"] = c.Operator.ToString();
                break;

            case ClassCondition c:
                obj["classId"] = c.ClassId.Value.ToString();
                break;

            case StatCondition c:
                obj["statKey"] = c.StatKey;
                obj["value"] = c.Value;
                obj["operator"] = c.Operator.ToString();
                break;

            case VitalPercentCondition c:
                obj["vital"] = c.Vital.ToString();
                obj["percent"] = c.Percent;
                obj["operator"] = c.Operator.ToString();
                break;

            case HasItemCondition c:
                obj["item"] = c.Item.Value.ToString();
                obj["amount"] = c.Amount;
                break;

            case ItemEquippedCondition c:
                obj["item"] = c.Item.Value.ToString();
                break;

            case FreeBagSlotsCondition c:
                obj["slots"] = c.Slots;
                break;

            case QuestStateCondition c:
                obj["quest"] = c.Quest.Value.ToString();
                obj["state"] = c.State.ToString();
                break;

            case VariableCondition c:
                obj["key"] = c.Key;
                obj["scope"] = c.Scope.ToString();
                obj["operator"] = c.Operator.ToString();
                obj["value"] = c.Value;
                if (c.OtherKey is not null)
                {
                    obj["otherKey"] = c.OtherKey;
                }

                if (c.OtherScope is { } otherScope)
                {
                    obj["otherScope"] = otherScope.ToString();
                }

                break;

            case MapCondition c:
                obj["map"] = c.Map.Value.ToString();
                break;

            case PartySizeCondition c:
                obj["size"] = c.Size;
                obj["operator"] = c.Operator.ToString();
                break;

            case ChanceCondition c:
                obj["percent"] = c.Percent;
                break;

            case FormulaCondition c:
                obj["expression"] = c.Expression;
                break;

            case HasStatusCondition c:
                obj["status"] = c.Status;
                if (c.MinStacks > 1)
                {
                    obj["minStacks"] = c.MinStacks;
                }

                if (c.Category != StatusCategory.None)
                {
                    obj["category"] = c.Category.ToString();
                }

                break;

            case AllCondition c:
                obj["conditions"] = WriteArray(c.Conditions);
                break;

            case AnyCondition c:
                obj["conditions"] = WriteArray(c.Conditions);
                break;

            case NoneCondition c:
                obj["conditions"] = WriteArray(c.Conditions);
                break;

            default:
                throw new NotSupportedException($"Unsupported condition type '{condition.GetType().Name}'.");
        }

        if (condition.FailureMessage is not null)
        {
            obj["failureMessage"] = condition.FailureMessage;
        }

        if (condition.Hidden)
        {
            obj["hidden"] = true;
        }

        return obj;
    }

    /// <summary>Deserializes a list of conditions from a JSON string.</summary>
    public static bool TryDeserializeList(
        string? json,
        out ImmutableArray<Condition> conditions,
        out string? error)
    {
        conditions = ImmutableArray<Condition>.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return TryReadList(doc.RootElement, 0, out conditions, out error);
        }
        catch (JsonException ex)
        {
            error = $"Invalid condition JSON: {ex.Message}";
            return false;
        }
    }

    /// <summary>Reads a JSON array of conditions from a <see cref="JsonElement"/>.</summary>
    public static bool TryReadList(
        JsonElement element,
        int depth,
        out ImmutableArray<Condition> conditions,
        out string? error)
    {
        conditions = ImmutableArray<Condition>.Empty;
        error = null;

        if (element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            error = "Conditions must be a JSON array.";
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<Condition>();
        foreach (var item in element.EnumerateArray())
        {
            if (builder.Count >= ConditionLimits.MaxConditionsPerList)
            {
                error = $"Condition list exceeds maximum of {ConditionLimits.MaxConditionsPerList} entries.";
                return false;
            }

            if (!TryReadOne(item, depth, out var condition, out error))
            {
                return false;
            }

            builder.Add(condition!);
        }

        conditions = builder.ToImmutable();
        return true;
    }

    /// <summary>Reads a single <see cref="Condition"/> from a <see cref="JsonElement"/>.</summary>
    public static bool TryReadOne(
        JsonElement element,
        int depth,
        out Condition? condition,
        out string? error)
    {
        condition = null;
        error = null;

        if (depth > ConditionLimits.MaxDepth)
        {
            error = $"Condition nesting exceeds maximum depth of {ConditionLimits.MaxDepth}.";
            return false;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            error = "Each condition must be a JSON object.";
            return false;
        }

        if (!element.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
        {
            error = "Condition is missing required string field 'type'.";
            return false;
        }

        var type = typeProp.GetString()!;
        var failureMessage = element.TryGetProperty("failureMessage", out var fm) && fm.ValueKind == JsonValueKind.String
            ? fm.GetString()
            : null;
        var hidden = element.TryGetProperty("hidden", out var hid) && hid.ValueKind == JsonValueKind.True;

        Condition? parsed;
        switch (type)
        {
            case ConditionTypes.Level:
                parsed = new LevelCondition(
                    ReadInt(element, "value", 1),
                    ReadEnum(element, "operator", ComparisonOperator.GreaterOrEqual));
                break;

            case ConditionTypes.Class:
                if (!TryReadGuid(element, "classId", out var classGuid))
                {
                    error = "Condition 'class' requires a valid GUID 'classId'.";
                    return false;
                }

                parsed = new ClassCondition(new ContentId<ClassDefinition>(classGuid));
                break;

            case ConditionTypes.Stat:
            {
                var statKey = ReadString(element, "statKey");
                if (string.IsNullOrWhiteSpace(statKey))
                {
                    error = "Condition 'stat' requires a non-empty 'statKey'.";
                    return false;
                }

                parsed = new StatCondition(
                    statKey,
                    ReadInt(element, "value", 0),
                    ReadEnum(element, "operator", ComparisonOperator.GreaterOrEqual));
                break;
            }

            case ConditionTypes.VitalPercent:
                parsed = new VitalPercentCondition(
                    ReadEnum(element, "vital", VitalKind.Hp),
                    ReadInt(element, "percent", 50),
                    ReadEnum(element, "operator", ComparisonOperator.GreaterOrEqual));
                break;

            case ConditionTypes.HasItem:
                if (!TryReadGuid(element, "item", out var hasItemGuid))
                {
                    error = "Condition 'has_item' requires a valid GUID 'item'.";
                    return false;
                }

                parsed = new HasItemCondition(new ContentId<ItemDefinition>(hasItemGuid), Math.Max(1, ReadInt(element, "amount", 1)));
                break;

            case ConditionTypes.ItemEquipped:
                if (!TryReadGuid(element, "item", out var eqItemGuid))
                {
                    error = "Condition 'item_equipped' requires a valid GUID 'item'.";
                    return false;
                }

                parsed = new ItemEquippedCondition(new ContentId<ItemDefinition>(eqItemGuid));
                break;

            case ConditionTypes.FreeBagSlots:
                parsed = new FreeBagSlotsCondition(Math.Max(1, ReadInt(element, "slots", 1)));
                break;

            case ConditionTypes.QuestState:
                if (!TryReadGuid(element, "quest", out var questGuid))
                {
                    error = "Condition 'quest_state' requires a valid GUID 'quest'.";
                    return false;
                }

                parsed = new QuestStateCondition(
                    new ContentId<QuestDefinition>(questGuid),
                    ReadEnum(element, "state", QuestState.Done));
                break;

            case ConditionTypes.Variable:
            {
                var key = ReadString(element, "key");
                if (!VariableDefinition.IsValidKey(key))
                {
                    error = $"Condition 'variable' has invalid key '{key}'.";
                    return false;
                }

                var otherKey = ReadString(element, "otherKey");
                VariableScope? otherScope = element.TryGetProperty("otherScope", out var osEl) && osEl.ValueKind == JsonValueKind.String
                    && Enum.TryParse<VariableScope>(osEl.GetString(), ignoreCase: true, out var parsedOs)
                    ? parsedOs
                    : null;
                parsed = new VariableCondition(
                    key!,
                    ReadEnum(element, "scope", VariableScope.Character),
                    ReadEnum(element, "operator", ComparisonOperator.Equal),
                    ReadLong(element, "value", 1),
                    otherKey,
                    otherScope);
                break;
            }

            case ConditionTypes.Map:
                if (!TryReadGuid(element, "map", out var mapGuid))
                {
                    error = "Condition 'map' requires a valid GUID 'map'.";
                    return false;
                }

                parsed = new MapCondition(new MapId(mapGuid));
                break;

            case ConditionTypes.PartySize:
                parsed = new PartySizeCondition(
                    ReadInt(element, "size", 2),
                    ReadEnum(element, "operator", ComparisonOperator.GreaterOrEqual));
                break;

            case ConditionTypes.Chance:
                parsed = new ChanceCondition(Math.Clamp(ReadInt(element, "percent", 50), 0, 100));
                break;

            case ConditionTypes.Formula:
            {
                var expr = ReadString(element, "expression");
                if (!Formulas.Formula.TryParse(expr, out _, out var fErr))
                {
                    error = $"Condition 'formula' has invalid expression: {fErr?.Message}";
                    return false;
                }

                parsed = new FormulaCondition(expr!);
                break;
            }

            case ConditionTypes.HasStatus:
            {
                var status = ReadString(element, "status") ?? string.Empty;
                var category = ReadEnum(element, "category", StatusCategory.None);
                if (string.IsNullOrWhiteSpace(status) && category == StatusCategory.None)
                {
                    error = "Condition 'has_status' requires a non-empty 'status' key or a 'category'.";
                    return false;
                }

                parsed = new HasStatusCondition(
                    status,
                    Math.Max(1, ReadInt(element, "minStacks", 1)),
                    category);
                break;
            }

            case ConditionTypes.All:
            case ConditionTypes.Any:
            case ConditionTypes.None:
            {
                if (!element.TryGetProperty("conditions", out var childrenEl)
                    || !TryReadList(childrenEl, depth + 1, out var children, out error))
                {
                    error ??= $"Composite condition '{type}' requires a 'conditions' array.";
                    return false;
                }

                parsed = type switch
                {
                    ConditionTypes.All => new AllCondition(children),
                    ConditionTypes.Any => new AnyCondition(children),
                    _ => new NoneCondition(children),
                };
                break;
            }

            default:
                error = $"Unknown condition type '{type}'.";
                return false;
        }

        condition = parsed with { FailureMessage = failureMessage, Hidden = hidden };
        return true;
    }

    private static int ReadInt(JsonElement el, string name, int fallback) =>
        el.TryGetProperty(name, out var prop) && prop.TryGetInt32(out var v) ? v : fallback;

    private static long ReadLong(JsonElement el, string name, long fallback) =>
        el.TryGetProperty(name, out var prop) && prop.TryGetInt64(out var v) ? v : fallback;

    private static string? ReadString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static bool TryReadGuid(JsonElement el, string name, out Guid value)
    {
        value = Guid.Empty;
        return el.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.String
            && Guid.TryParse(prop.GetString(), out value);
    }

    private static TEnum ReadEnum<TEnum>(JsonElement el, string name, TEnum fallback)
        where TEnum : struct, Enum =>
        el.TryGetProperty(name, out var prop)
        && prop.ValueKind == JsonValueKind.String
        && Enum.TryParse<TEnum>(prop.GetString(), ignoreCase: true, out var parsed)
            ? parsed
            : fallback;
}
