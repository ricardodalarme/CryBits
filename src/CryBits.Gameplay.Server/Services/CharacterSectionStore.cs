using System.Text.Json;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Simulation.State;

namespace CryBits.Gameplay.Server.Services;

/// <summary>
/// One typed entry kept in a feature's <see cref="CharacterSectionStore"/>.
/// </summary>
public readonly record struct SectionValue(SectionValueKind Kind, bool SwitchValue, long NumberValue, string? TextValue)
{
    /// <summary>Creates a boolean switch value.</summary>
    public static SectionValue FromSwitch(bool value) => new(SectionValueKind.Switch, value, value ? 1L : 0L, null);

    /// <summary>Creates an integer value.</summary>
    public static SectionValue FromNumber(long value) => new(SectionValueKind.Number, value != 0L, value, null);

    /// <summary>Creates a text value.</summary>
    public static SectionValue FromText(string? value)
    {
        var text = value ?? string.Empty;
        return new(SectionValueKind.Text, text.Length > 0, 0L, text);
    }
}

/// <summary>The stored kind of one <see cref="SectionValue"/>.</summary>
public enum SectionValueKind
{
    /// <summary>A boolean switch.</summary>
    Switch = 0,

    /// <summary>A 64-bit integer.</summary>
    Number = 1,

    /// <summary>A string value.</summary>
    Text = 2,
}

/// <summary>
/// A deterministic, undo-safe, per-character key-value store saved in its own
/// <see cref="ModuleSaveSection"/>. Used by built-in features so their internal data stays out of the
/// game maker's <c>VariableStore</c>.
/// </summary>
public abstract class CharacterSectionStore(string sectionName, int maxEntriesPerCharacter = 4096)
    : ICharacterSaveState,
        ITickUndo
{
    private readonly Dictionary<Guid, Dictionary<string, SectionValue>> _owners = [];
    private readonly Dictionary<Guid, string> _unreadable = [];
    private readonly Dictionary<Guid, string> _serialized = [];
    private readonly List<Replaced> _replaced = [];
    private bool _marking;

    /// <inheritdoc />
    public string SectionName { get; } = sectionName;

    /// <summary>Gets the stored value for a key, if present.</summary>
    public bool TryGet(Guid ownerId, string key, out SectionValue value)
    {
        if (_owners.TryGetValue(ownerId, out var map))
        {
            return map.TryGetValue(key, out value);
        }

        value = default;
        return false;
    }

    /// <summary>Gets a boolean switch (false when missing).</summary>
    public bool GetSwitch(Guid ownerId, string key) => TryGet(ownerId, key, out var value) && value.SwitchValue;

    /// <summary>Gets an integer (0 when missing).</summary>
    public long GetNumber(Guid ownerId, string key) => TryGet(ownerId, key, out var value) ? value.NumberValue : 0L;

    /// <summary>Gets a string (empty when missing).</summary>
    public string GetText(Guid ownerId, string key) =>
        TryGet(ownerId, key, out var value) ? value.TextValue ?? string.Empty : string.Empty;

    /// <summary>Sets a boolean switch.</summary>
    public bool SetSwitch(Guid ownerId, string key, bool value) => Set(ownerId, key, SectionValue.FromSwitch(value));

    /// <summary>Sets an integer value.</summary>
    public bool SetNumber(Guid ownerId, string key, long value) => Set(ownerId, key, SectionValue.FromNumber(value));

    /// <summary>Sets a string value.</summary>
    public bool SetText(Guid ownerId, string key, string? value) => Set(ownerId, key, SectionValue.FromText(value));

    /// <summary>Removes one key for a character.</summary>
    public bool Remove(Guid ownerId, string key)
    {
        if (!_owners.TryGetValue(ownerId, out var map) || !map.TryGetValue(key, out var previous))
        {
            return false;
        }

        if (_marking)
        {
            _replaced.Add(new Replaced(ownerId, key, previous));
        }

        map.Remove(key);
        _serialized.Remove(ownerId);
        return true;
    }

    /// <inheritdoc />
    public void ClearOwner(Guid characterId)
    {
        _owners.Remove(characterId);
        _unreadable.Remove(characterId);
        _serialized.Remove(characterId);
    }

    /// <inheritdoc />
    public ModuleSaveSection? CaptureCharacterSection(EntityKey character)
    {
        if (_unreadable.TryGetValue(character.Value, out var kept))
        {
            return new ModuleSaveSection(SectionName, ModuleSaveSection.FirstVersion, kept);
        }

        if (!_owners.TryGetValue(character.Value, out var map))
        {
            return null;
        }

        if (map.Count == 0)
        {
            return new ModuleSaveSection(SectionName, ModuleSaveSection.FirstVersion, "{}");
        }

        if (!_serialized.TryGetValue(character.Value, out var json))
        {
            json = SerializeMap(map);
            _serialized[character.Value] = json;
        }

        return new ModuleSaveSection(SectionName, ModuleSaveSection.FirstVersion, json);
    }

    /// <inheritdoc />
    public bool TryRestoreCharacterSection(EntityKey character, string json)
    {
        var whole = TryDeserializeMap(json, out var entries);
        if (!whole)
        {
            _unreadable[character.Value] = json;
        }

        var map = GetOrCreate(character.Value);
        _serialized.Remove(character.Value);
        map.Clear();
        var count = 0;
        foreach (var (key, value) in entries)
        {
            if (count++ >= maxEntriesPerCharacter)
            {
                whole = false;
                _unreadable[character.Value] = json;
                break;
            }

            map[key] = value;
        }

        return whole;
    }

    void ITickUndo.Mark()
    {
        _replaced.Clear();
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
            var (ownerId, key, previous) = _replaced[index];
            var map = GetOrCreate(ownerId);
            if (previous is { } held)
            {
                map[key] = held;
            }
            else
            {
                map.Remove(key);
            }

            _serialized.Remove(ownerId);
        }

        _replaced.Clear();
    }

    private bool Set(Guid ownerId, string key, SectionValue next)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var map = GetOrCreate(ownerId);
        if (!map.ContainsKey(key) && map.Count >= maxEntriesPerCharacter)
        {
            return false;
        }

        var held = map.TryGetValue(key, out var previous);
        if (held && previous.Equals(next))
        {
            return true;
        }

        if (_marking)
        {
            _replaced.Add(new Replaced(ownerId, key, held ? previous : null));
        }

        map[key] = next;
        _serialized.Remove(ownerId);
        return true;
    }

    private Dictionary<string, SectionValue> GetOrCreate(Guid ownerId)
    {
        if (!_owners.TryGetValue(ownerId, out var map))
        {
            map = [with(StringComparer.Ordinal)];
            _owners[ownerId] = map;
        }

        return map;
    }

    private static string SerializeMap(Dictionary<string, SectionValue> map)
    {
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        foreach (var key in map.Keys.Order(StringComparer.Ordinal))
        {
            var value = map[key];
            writer.WritePropertyName(key);
            writer.WriteStartObject();
            switch (value.Kind)
            {
                case SectionValueKind.Switch:
                    writer.WriteString("k", "s");
                    writer.WriteBoolean("v", value.SwitchValue);
                    break;
                case SectionValueKind.Number:
                    writer.WriteString("k", "n");
                    writer.WriteNumber("v", value.NumberValue);
                    break;
                default:
                    writer.WriteString("k", "t");
                    writer.WriteString("v", value.TextValue ?? string.Empty);
                    break;
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.Flush();
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static bool TryDeserializeMap(string json, out List<(string Key, SectionValue Value)> entries)
    {
        entries = [];
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var whole = true;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var item = property.Value;
                if (
                    item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("k", out var kindProp)
                    || !item.TryGetProperty("v", out var valueProp)
                )
                {
                    whole = false;
                    continue;
                }

                switch (kindProp.GetString())
                {
                    case "s" when valueProp.ValueKind is JsonValueKind.True or JsonValueKind.False:
                        entries.Add((property.Name, SectionValue.FromSwitch(valueProp.GetBoolean())));
                        break;
                    case "n" when valueProp.TryGetInt64(out var number):
                        entries.Add((property.Name, SectionValue.FromNumber(number)));
                        break;
                    case "t" when valueProp.ValueKind == JsonValueKind.String:
                        entries.Add((property.Name, SectionValue.FromText(valueProp.GetString())));
                        break;
                    default:
                        whole = false;
                        break;
                }
            }

            return whole;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private readonly record struct Replaced(Guid OwnerId, string Key, SectionValue? Previous);
}
