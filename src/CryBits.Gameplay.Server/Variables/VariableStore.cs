using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Contracts.Modules;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Simulation.State;

namespace CryBits.Gameplay.Server.Variables;

/// <summary>
/// One typed variable value stored in <see cref="VariableStore"/>.
/// </summary>
public readonly record struct VariableValue(VariableType Kind, bool SwitchValue, long NumberValue, string? TextValue)
{
    /// <summary>Creates a switch value.</summary>
    public static VariableValue FromSwitch(bool value) => new(VariableType.Switch, value, value ? 1L : 0L, null);

    /// <summary>Creates a whole-number value.</summary>
    public static VariableValue FromNumber(long value) => new(VariableType.Number, value != 0L, value, null);

    /// <summary>Creates a text value, truncated to <see cref="VariableDefinition.MaxTextLength"/>.</summary>
    public static VariableValue FromText(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > VariableDefinition.MaxTextLength)
        {
            text = text[..VariableDefinition.MaxTextLength];
        }

        return new(VariableType.Text, text.Length > 0, 0L, text);
    }

    /// <summary>Formats the value for text interpolation.</summary>
    public string ToDisplayString() =>
        Kind switch
        {
            VariableType.Switch => SwitchValue ? "true" : "false",
            VariableType.Number => NumberValue.ToString(CultureInfo.InvariantCulture),
            VariableType.Text => TextValue ?? string.Empty,
            _ => string.Empty,
        };
}

/// <summary>
/// Records one variable mutation so quests, events, or diagnostics can react deterministically.
/// </summary>
public readonly record struct VariableChange(
    VariableScope Scope,
    Guid OwnerId,
    string Key,
    VariableValue Previous,
    VariableValue Current
);

/// <summary>
/// Deterministic store for character, world, and scoped game variables and switches.
/// </summary>
/// <remarks>
/// <para>
/// Character variables are saved in a versioned <see cref="ModuleSaveSection"/> named
/// <see cref="CharacterSectionName"/>, so old character saves load cleanly and new saves preserve every
/// character variable across restarts.
/// </para>
/// <para>
/// World variables serialize deterministically in sorted key order via <see cref="ExportWorldJson"/> and
/// <see cref="TryImportWorldJson"/>, and numeric mutations apply saturating arithmetic sequentially so
/// concurrent players changing the same world variable never lose an update.
/// </para>
/// </remarks>
public sealed class VariableStore : ISavedState, ITickUndo
{
    /// <summary>The key the world-scoped variables are saved under.</summary>
    public const string SavedKey = "world";

    string ISavedState.Key => SavedKey;

    long ISavedState.Revision => WorldRevision;

    string ISavedState.Write() => ExportWorldJson();

    bool ISavedState.TryRead(string data) => TryImportWorldJson(data);

    void ITickUndo.Mark()
    {
        _replaced.Clear();
        _markedChanges = _changes.Count;
        _marking = true;
    }

    void ITickUndo.Undo()
    {
        if (!_marking)
        {
            return;
        }

        _marking = false;
        for (var index = _replaced.Count - 1; index >= 0; index--)
        {
            var (scope, ownerId, key, previous) = _replaced[index];
            if (scope == VariableScope.World)
            {
                lock (_worldGate)
                {
                    Put(_world, key, previous);
                    _worldRevision++;
                }
            }
            else
            {
                Put(GetOrCreateScoped(scope, ownerId), key, previous);
                _serialized.Remove(ownerId);
            }
        }

        _replaced.Clear();
        if (_changes.Count > _markedChanges)
        {
            _changes.RemoveRange(_markedChanges, _changes.Count - _markedChanges);
        }

        static void Put(Dictionary<string, VariableValue> map, string key, VariableValue? value)
        {
            if (value is { } held)
            {
                map[key] = held;
            }
            else
            {
                map.Remove(key);
            }
        }
    }

    /// <summary>The <see cref="ModuleSaveSection.Name"/> used to persist character variables.</summary>
    public const string CharacterSectionName = "rpg.variables";

    /// <summary>
    /// The maximum number of variables stored per owner, not counting what the engine keeps about maps.
    /// </summary>
    public const int MaxVariablesPerOwner = 4096;

    /// <summary>
    /// The maximum number of notes and explored chunks stored per owner. They have their own room, so a
    /// well-travelled character can still store what quests, events and loot need.
    /// </summary>
    public const int MaxMapVariablesPerOwner = 4096;

    /// <summary>The maximum number of world-scoped variables.</summary>
    public const int MaxWorldVariables = 1024;

    private readonly Lock _worldGate = new();
    private readonly Dictionary<string, VariableValue> _world = [with(StringComparer.Ordinal)];
    private readonly Dictionary<(VariableScope Scope, Guid OwnerId), Dictionary<string, VariableValue>> _scoped = [];
    private readonly Dictionary<Guid, string> _unreadable = [];

    // Every character is offered to the save each tick, so its text is kept until a variable changes.
    private readonly Dictionary<Guid, string> _serialized = [];
    private readonly List<VariableChange> _changes = [];
    private long _worldRevision;

    // What each write since the last mark replaced, so that it can be put back.
    private readonly List<Replaced> _replaced = [];
    private bool _marking;
    private int _markedChanges;

    /// <summary>Monotonically increasing revision bumped whenever a world-scope variable changes.</summary>
    public long WorldRevision
    {
        get
        {
            lock (_worldGate)
            {
                return _worldRevision;
            }
        }
    }

    /// <summary>Changes recorded since the last <see cref="DrainChanges"/> call.</summary>
    public IReadOnlyList<VariableChange> PendingChanges => _changes;

    /// <summary>Drains and returns all pending variable changes in deterministic order.</summary>
    public ImmutableArray<VariableChange> DrainChanges()
    {
        if (_changes.Count == 0)
        {
            return [];
        }

        var result = _changes.ToImmutableArray();
        _changes.Clear();
        return result;
    }

    /// <summary>Reads a switch variable, returning <paramref name="defaultValue"/> when unset.</summary>
    public bool GetSwitch(VariableScope scope, Guid ownerId, string key, bool defaultValue = false) =>
        TryGet(scope, ownerId, key, out var value) ? value.SwitchValue : defaultValue;

    /// <summary>Reads a numeric variable, returning <paramref name="defaultValue"/> when unset.</summary>
    public long GetNumber(VariableScope scope, Guid ownerId, string key, long defaultValue = 0L) =>
        TryGet(scope, ownerId, key, out var value) ? value.NumberValue : defaultValue;

    /// <summary>Reads a text variable, returning <paramref name="defaultValue"/> when unset.</summary>
    public string GetText(VariableScope scope, Guid ownerId, string key, string defaultValue = "") =>
        TryGet(scope, ownerId, key, out var value) ? (value.TextValue ?? value.ToDisplayString()) : defaultValue;

    /// <summary>Reads a character switch.</summary>
    public bool GetCharacterSwitch(EntityKey character, string key, bool defaultValue = false) =>
        GetSwitch(VariableScope.Character, character.Value, key, defaultValue);

    /// <summary>Reads a character number.</summary>
    public long GetCharacterNumber(EntityKey character, string key, long defaultValue = 0L) =>
        GetNumber(VariableScope.Character, character.Value, key, defaultValue);

    /// <summary>Reads a world switch.</summary>
    public bool GetWorldSwitch(string key, bool defaultValue = false) =>
        GetSwitch(VariableScope.World, Guid.Empty, key, defaultValue);

    /// <summary>Reads a world number.</summary>
    public long GetWorldNumber(string key, long defaultValue = 0L) =>
        GetNumber(VariableScope.World, Guid.Empty, key, defaultValue);

    /// <summary>Attempts to read a variable's raw typed value.</summary>
    public bool TryGet(VariableScope scope, Guid ownerId, string key, out VariableValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (scope == VariableScope.World)
        {
            lock (_worldGate)
            {
                return _world.TryGetValue(key, out value);
            }
        }

        if (_scoped.TryGetValue((scope, ownerId), out var map))
        {
            return map.TryGetValue(key, out value);
        }

        value = default;
        return false;
    }

    /// <summary>Sets a switch variable.</summary>
    public bool SetSwitch(VariableScope scope, Guid ownerId, string key, bool value) =>
        SetRaw(scope, ownerId, key, VariableValue.FromSwitch(value));

    /// <summary>Sets a numeric variable with optional inclusive bounds.</summary>
    public bool SetNumber(
        VariableScope scope,
        Guid ownerId,
        string key,
        long value,
        long? minValue = null,
        long? maxValue = null
    ) => SetRaw(scope, ownerId, key, VariableValue.FromNumber(Clamp(value, minValue, maxValue)));

    /// <summary>Sets a text variable.</summary>
    public bool SetText(VariableScope scope, Guid ownerId, string key, string? value) =>
        SetRaw(scope, ownerId, key, VariableValue.FromText(value));

    /// <summary>
    /// Applies a deterministic <see cref="VariableOperation"/> to a variable, returning the resulting value.
    /// </summary>
    public bool ApplyOperation(
        VariableScope scope,
        Guid ownerId,
        string key,
        VariableOperation operation,
        long operand,
        long operandMax = 0L,
        DeterministicRandom? random = null,
        long? minValue = null,
        long? maxValue = null
    )
    {
        if (!VariableDefinition.IsValidKey(key))
        {
            return false;
        }

        TryGet(scope, ownerId, key, out var current);
        VariableValue next;
        switch (operation)
        {
            case VariableOperation.Set:
                next = VariableValue.FromNumber(Clamp(operand, minValue, maxValue));
                break;

            case VariableOperation.Add:
                next = VariableValue.FromNumber(Clamp(SaturatingAdd(current.NumberValue, operand), minValue, maxValue));
                break;

            case VariableOperation.Subtract:
                next = VariableValue.FromNumber(
                    Clamp(SaturatingSubtract(current.NumberValue, operand), minValue, maxValue)
                );
                break;

            case VariableOperation.Multiply:
                next = VariableValue.FromNumber(
                    Clamp(SaturatingMultiply(current.NumberValue, operand), minValue, maxValue)
                );
                break;

            case VariableOperation.Toggle:
                next = VariableValue.FromSwitch(!current.SwitchValue);
                break;

            case VariableOperation.Random:
            {
                var lo = Math.Min(operand, operandMax);
                var hi = Math.Max(operand, operandMax);
                long rolled;
                if (lo == hi)
                {
                    rolled = lo;
                }
                else if (random.HasValue)
                {
                    var rng = random.Value;
                    var span = (ulong)(hi - lo) + 1UL;
                    rolled = span == 0UL ? (long)rng.NextUInt64() : lo + (long)(rng.NextUInt64() % span);
                }
                else
                {
                    rolled = lo + (long)((ulong)(hi - lo) / 2UL);
                }

                next = VariableValue.FromNumber(Clamp(rolled, minValue, maxValue));
                break;
            }

            default:
                return false;
        }

        return SetRaw(scope, ownerId, key, next);
    }

    /// <summary>
    /// Builds a <see cref="FormulaValueResolver"/> that resolves <c>var.&lt;key&gt;</c> (character scope)
    /// and <c>world.&lt;key&gt;</c> (world scope) for use with <see cref="Formula"/>.
    /// </summary>
    public FormulaValueResolver CreateFormulaResolver(EntityKey character) =>
        (name, out value) =>
        {
            if (name.StartsWith("var.", StringComparison.Ordinal))
            {
                var key = name["var.".Length..].ToString();
                value = GetCharacterNumber(character, key);
                return true;
            }

            if (name.StartsWith("world.", StringComparison.Ordinal))
            {
                var key = name["world.".Length..].ToString();
                value = GetWorldNumber(key);
                return true;
            }

            value = 0L;
            return false;
        };

    /// <summary>
    /// Replaces <c>{var.key}</c> and <c>{world.key}</c> placeholders in <paramref name="template"/>.
    /// </summary>
    /// <param name="template">The text template containing optional placeholders.</param>
    /// <param name="character">The character viewing the text.</param>
    /// <param name="isVisible">
    /// Optional visibility predicate; when supplied, hidden variables are left blank so server-only
    /// state never leaks to clients.
    /// </param>
    public string InterpolateText(
        string template,
        EntityKey character,
        Func<VariableScope, string, bool>? isVisible = null
    )
    {
        if (string.IsNullOrEmpty(template) || !template.Contains('{', StringComparison.Ordinal))
        {
            return template;
        }

        var sb = new StringBuilder(template.Length);
        var index = 0;
        while (index < template.Length)
        {
            var open = template.IndexOf('{', index, StringComparison.Ordinal);
            if (open < 0)
            {
                sb.Append(template, index, template.Length - index);
                break;
            }

            sb.Append(template, index, open - index);
            var close = template.IndexOf('}', open + 1, StringComparison.Ordinal);
            if (close < 0)
            {
                sb.Append(template, open, template.Length - open);
                break;
            }

            var token = template.Substring(open + 1, close - open - 1);
            if (token.StartsWith("var.", StringComparison.Ordinal))
            {
                var key = token["var.".Length..];
                if (isVisible is null || isVisible(VariableScope.Character, key))
                {
                    sb.Append(
                        TryGet(VariableScope.Character, character.Value, key, out var v) ? v.ToDisplayString() : "0"
                    );
                }
            }
            else if (token.StartsWith("world.", StringComparison.Ordinal))
            {
                var key = token["world.".Length..];
                if (isVisible is null || isVisible(VariableScope.World, key))
                {
                    sb.Append(TryGet(VariableScope.World, Guid.Empty, key, out var v) ? v.ToDisplayString() : "0");
                }
            }
            else
            {
                sb.Append('{').Append(token).Append('}');
            }

            index = close + 1;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Captures a character's variables into a deterministic <see cref="ModuleSaveSection"/>, or returns
    /// <see langword="null"/> when the character has no stored variables.
    /// </summary>
    public ModuleSaveSection? CaptureCharacterSection(EntityKey character)
    {
        // A section that was not understood is saved back as it was, so a later version can still read it.
        if (_unreadable.TryGetValue(character.Value, out var kept))
        {
            return new ModuleSaveSection(CharacterSectionName, ModuleSaveSection.FirstVersion, kept);
        }

        if (!_scoped.TryGetValue((VariableScope.Character, character.Value), out var map) || map.Count == 0)
        {
            return null;
        }

        if (!_serialized.TryGetValue(character.Value, out var json))
        {
            json = SerializeMap(map);
            _serialized.Add(character.Value, json);
        }

        return new ModuleSaveSection(CharacterSectionName, ModuleSaveSection.FirstVersion, json);
    }

    /// <summary>
    /// Restores a character's variables from a saved <see cref="ModuleSaveSection"/> payload.
    /// </summary>
    /// <remarks>
    /// Returns <see langword="false"/> when any of it could not be read. What could be read is restored, and
    /// the owner keeps saving the payload unchanged until <see cref="ClearOwner"/>.
    /// </remarks>
    public bool TryRestoreCharacterSection(EntityKey character, string json)
    {
        var whole = TryDeserializeMap(json, out var entries);
        if (!whole)
        {
            _unreadable[character.Value] = json;
        }

        var map = GetOrCreateScoped(VariableScope.Character, character.Value);
        _serialized.Remove(character.Value);
        map.Clear();
        var aboutMaps = 0;
        var others = 0;
        foreach (var (key, value) in entries)
        {
            if (IsAboutMaps(key) ? aboutMaps++ < MaxMapVariablesPerOwner : others++ < MaxVariablesPerOwner)
            {
                map[key] = value;
            }
        }

        return whole;
    }

    /// <summary>Serializes all world variables in sorted key order for durable storage.</summary>
    public string ExportWorldJson()
    {
        lock (_worldGate)
        {
            return SerializeMap(_world);
        }
    }

    /// <summary>Atomically captures the current world revision and serialized JSON for off-tick persistence.</summary>
    public (long Revision, string Json) CaptureWorldSnapshot()
    {
        lock (_worldGate)
        {
            return (_worldRevision, SerializeMap(_world));
        }
    }

    /// <summary>Restores world variables from JSON produced by <see cref="ExportWorldJson"/>.</summary>
    public bool TryImportWorldJson(string json)
    {
        if (!TryDeserializeMap(json, out var entries))
        {
            return false;
        }

        lock (_worldGate)
        {
            _world.Clear();
            foreach (var (key, value) in entries)
            {
                if (_world.Count >= MaxWorldVariables)
                {
                    break;
                }

                _world[key] = value;
            }

            _worldRevision++;
        }

        return true;
    }

    /// <summary>Removes all transient variables for a character (e.g. on logout).</summary>
    public void ClearOwner(VariableScope scope, Guid ownerId)
    {
        if (scope != VariableScope.World)
        {
            _scoped.Remove((scope, ownerId));
            if (scope == VariableScope.Character)
            {
                _unreadable.Remove(ownerId);
                _serialized.Remove(ownerId);
            }
        }
    }

    private bool SetRaw(VariableScope scope, Guid ownerId, string key, VariableValue next)
    {
        if (!VariableDefinition.IsValidKey(key))
        {
            return false;
        }

        if (scope == VariableScope.World)
        {
            VariableValue prev;
            lock (_worldGate)
            {
                if (!_world.ContainsKey(key) && _world.Count >= MaxWorldVariables)
                {
                    return false;
                }

                var existed = _world.TryGetValue(key, out prev);
                if (_marking)
                {
                    _replaced.Add(new Replaced(scope, Guid.Empty, key, existed ? prev : null));
                }

                _world[key] = next;
                if (!prev.Equals(next))
                {
                    _worldRevision++;
                }
            }

            if (!prev.Equals(next))
            {
                _changes.Add(new VariableChange(scope, Guid.Empty, key, prev, next));
            }

            return true;
        }

        var map = GetOrCreateScoped(scope, ownerId);
        if (!map.ContainsKey(key) && IsFull(map, IsAboutMaps(key)))
        {
            return false;
        }

        var held = map.TryGetValue(key, out var previous);
        if (_marking)
        {
            _replaced.Add(new Replaced(scope, ownerId, key, held ? previous : null));
        }

        map[key] = next;
        if (scope == VariableScope.Character && (!held || !previous.Equals(next)))
        {
            _serialized.Remove(ownerId);
        }

        // Explored ground changes as characters walk, and is nothing quests or events react to.
        if (key.StartsWith(Maps.Explored.KeyPrefix, StringComparison.Ordinal))
        {
            return true;
        }

        if (!previous.Equals(next))
        {
            _changes.Add(new VariableChange(scope, ownerId, key, previous, next));
        }

        return true;
    }

    private readonly record struct Replaced(VariableScope Scope, Guid OwnerId, string Key, VariableValue? Previous);

    private static bool IsAboutMaps(string key) =>
        key.StartsWith(Maps.Explored.KeyPrefix, StringComparison.Ordinal)
        || key.StartsWith(Maps.MapNotes.KeyPrefix, StringComparison.Ordinal);

    // Only a new key asks, and only a store near its limit has to count.
    private static bool IsFull(Dictionary<string, VariableValue> map, bool aboutMaps)
    {
        var limit = aboutMaps ? MaxMapVariablesPerOwner : MaxVariablesPerOwner;
        if (map.Count < limit)
        {
            return false;
        }

        var held = 0;
        foreach (var key in map.Keys)
        {
            if (IsAboutMaps(key) == aboutMaps)
            {
                held++;
            }
        }

        return held >= limit;
    }

    private Dictionary<string, VariableValue> GetOrCreateScoped(VariableScope scope, Guid ownerId)
    {
        var key = (scope, ownerId);
        if (!_scoped.TryGetValue(key, out var map))
        {
            map = [with(StringComparer.Ordinal)];
            _scoped[key] = map;
        }

        return map;
    }

    private static long Clamp(long value, long? min, long? max)
    {
        if (min.HasValue && value < min.Value)
        {
            value = min.Value;
        }

        if (max.HasValue && value > max.Value)
        {
            value = max.Value;
        }

        return value;
    }

    private static long SaturatingAdd(long left, long right)
    {
        var sum = (Int128)left + right;
        return sum > long.MaxValue ? long.MaxValue
            : sum < long.MinValue ? long.MinValue
            : (long)sum;
    }

    private static long SaturatingSubtract(long left, long right)
    {
        var diff = (Int128)left - right;
        return diff > long.MaxValue ? long.MaxValue
            : diff < long.MinValue ? long.MinValue
            : (long)diff;
    }

    private static long SaturatingMultiply(long left, long right)
    {
        var prod = (Int128)left * right;
        return prod > long.MaxValue ? long.MaxValue
            : prod < long.MinValue ? long.MinValue
            : (long)prod;
    }

    private static string SerializeMap(Dictionary<string, VariableValue> map)
    {
        var keys = map.Keys.ToArray();
        Array.Sort(keys, StringComparer.Ordinal);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var key in keys)
            {
                var v = map[key];
                writer.WritePropertyName(key);
                writer.WriteStartObject();
                writer.WriteString(
                    "k",
                    v.Kind switch
                    {
                        VariableType.Switch => "s",
                        VariableType.Number => "n",
                        _ => "t",
                    }
                );
                switch (v.Kind)
                {
                    case VariableType.Switch:
                        writer.WriteBoolean("v", v.SwitchValue);
                        break;
                    case VariableType.Number:
                        writer.WriteNumber("v", v.NumberValue);
                        break;
                    default:
                        writer.WriteString("v", v.TextValue ?? string.Empty);
                        break;
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static bool TryDeserializeMap(string json, out List<(string Key, VariableValue Value)> entries)
    {
        entries = [];
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var whole = true;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!VariableDefinition.IsValidKey(prop.Name) || prop.Value.ValueKind != JsonValueKind.Object)
                {
                    whole = false;
                    continue;
                }

                if (!prop.Value.TryGetProperty("k", out var kindEl) || !prop.Value.TryGetProperty("v", out var valEl))
                {
                    whole = false;
                    continue;
                }

                var kindStr = kindEl.GetString();
                VariableValue? parsed = kindStr switch
                {
                    "s" when valEl.ValueKind is JsonValueKind.True or JsonValueKind.False => VariableValue.FromSwitch(
                        valEl.GetBoolean()
                    ),
                    "n" when valEl.TryGetInt64(out var num) => VariableValue.FromNumber(num),
                    "t" when valEl.ValueKind == JsonValueKind.String => VariableValue.FromText(valEl.GetString()),
                    _ => null,
                };

                if (parsed.HasValue)
                {
                    entries.Add((prop.Name, parsed.Value));
                }
                else
                {
                    whole = false;
                }
            }

            return whole;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
