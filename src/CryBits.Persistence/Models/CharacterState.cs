using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Persistence.Models;

/// <summary>
/// The durable character document: everything needed to restore a character after a restart.
/// </summary>
/// <remarks>
/// <para>
/// The document is immutable value data with no serialization attribute. The storage provider
/// serializes it as its own document format (for example JSON) and stamps
/// <see cref="CharacterRecord.StateSchemaVersion"/> with <see cref="SchemaVersion"/>.
/// </para>
/// <para>
/// <see cref="SchemaVersion"/> lets a future migration distinguish older documents. The current
/// version is <see cref="CurrentSchemaVersion"/>; a document from a newer schema is rejected because
/// it cannot be read safely, while older versions are accepted so a migration can map them.
/// </para>
/// <para>
/// Slot collections are immutable and bounded: inventory <see cref="InventorySlotState.Capacity"/>,
/// equipment <see cref="EquipmentSlotState.Capacity"/>, and hotbar
/// <see cref="HotbarSlotState.Capacity"/>. Default arrays normalize to empty, slot indices never
/// repeat, and an empty reference uses the typed identity's <c>Empty</c> value.
/// </para>
/// <para>
/// This type deliberately does not reference the simulation. The server maps simulation snapshots to
/// this document at the persistence boundary.
/// </para>
/// </remarks>
/// <param name="SchemaVersion">The durable document schema version.</param>
/// <param name="Zone">The zone the character was last in.</param>
/// <param name="Map">The map the character was last on.</param>
/// <param name="Tile">The character's last tile.</param>
/// <param name="World">The character's last world position in sub-tile units.</param>
/// <param name="Facing">The character's last facing direction.</param>
/// <param name="ClassId">The character's class.</param>
/// <param name="DisplayName">The character's display name.</param>
/// <param name="Level">The character's level.</param>
/// <param name="Experience">The character's accumulated experience.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="AllocatedStats">The attribute points spent so far.</param>
/// <param name="Vitals">The current and maximum hit and magic points.</param>
/// <param name="Inventory">The occupied or explicitly empty inventory slots.</param>
/// <param name="Equipment">The equipped or explicitly empty equipment slots.</param>
/// <param name="Hotbar">The bound or unbound hotbar keys.</param>
/// <param name="Quests">The accepted and finished quest entries, with their objective defeat counts.</param>
/// <param name="PartyId">The durable party of the character, or <see langword="null"/> when none.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative timestamp of the last save.</param>
/// <param name="LookId">The chosen look definition identity, or <see langword="null"/> for the class fallback sprite.</param>
/// <param name="Sections">
/// The named, versioned module sections of the character, or a default array when the character has no
/// saved module data.
/// </param>
/// <param name="Stats">
/// The allocated values of the game's content-defined stats, stored by stat key, or a default array when
/// the character has none.
/// </param>
/// <param name="CustomEquipment">
/// The equipped items in content-defined equipment slots, or a default array when none are worn.
/// </param>
/// <param name="CustomVitals">
/// The current values of the game's content-defined vital pools, stored by vital key, or a default
/// array when the character has none.
/// </param>
/// <param name="Spells">Known spells in the order they were learned.</param>
/// <param name="ActiveStatuses">
/// Active status effects persisted across logout/login, or a default array when none are active.
/// </param>
public sealed record CharacterState(
    int SchemaVersion,
    ZoneId Zone,
    MapId Map,
    TilePosition Tile,
    WorldPosition World,
    Direction Facing,
    ContentId<ClassDefinition> ClassId,
    string DisplayName,
    int Level,
    long Experience,
    int StatPoints,
    StatBlock AllocatedStats,
    Vitals Vitals,
    ImmutableArray<InventorySlotState> Inventory,
    ImmutableArray<EquipmentSlotState> Equipment,
    ImmutableArray<HotbarSlotState> Hotbar,
    ImmutableArray<QuestSlotState> Quests,
    Guid? PartyId,
    long PlayedTicks,
    DateTimeOffset LastSeenAt,
    Guid? LookId = null,
    ImmutableArray<ModuleSaveSection> Sections = default,
    ImmutableArray<StatValueState> Stats = default,
    ImmutableArray<CustomEquipmentSlotState> CustomEquipment = default,
    ImmutableArray<CustomVitalState> CustomVitals = default,
    ImmutableArray<ActiveStatusState> ActiveStatuses = default,
    ImmutableArray<SpellState> Spells = default)
{
    /// <summary>The document schema version this build writes.</summary>
    public const int CurrentSchemaVersion = 5;

    /// <summary>The maximum display-name length accepted by the durable document.</summary>
    public const int MaxDisplayNameLength = 64;

    private readonly int _schemaVersion = ValidateSchemaVersion(SchemaVersion);
    private readonly ZoneId _zone = RequireZone(Zone);
    private readonly MapId _map = RequireMap(Map);
    private readonly ContentId<ClassDefinition> _classId = RequireClassId(ClassId);
    private readonly string _displayName = ValidateDisplayName(DisplayName);
    private readonly int _level = ValidateLevel(Level);
    private readonly long _experience = ValidateNonNegative(Experience, nameof(Experience));
    private readonly int _statPoints = ValidateNonNegative(StatPoints, nameof(StatPoints));
    private readonly Vitals _vitals = ValidateVitals(Vitals);
    private readonly ImmutableArray<InventorySlotState> _inventory = NormalizeInventory(Inventory);
    private readonly ImmutableArray<EquipmentSlotState> _equipment = NormalizeEquipment(Equipment);
    private readonly ImmutableArray<HotbarSlotState> _hotbar = NormalizeHotbar(Hotbar);
    private readonly ImmutableArray<QuestSlotState> _quests = NormalizeQuests(Quests);
    private readonly Guid? _partyId = ModelValidation.OptionalId(PartyId, nameof(PartyId));
    private readonly Guid? _lookId = ModelValidation.OptionalId(LookId, nameof(LookId));
    private readonly ImmutableArray<ModuleSaveSection> _sections = NormalizeSections(Sections);
    private readonly ImmutableArray<StatValueState> _stats = NormalizeStats(Stats);
    private readonly ImmutableArray<CustomEquipmentSlotState> _customEquipment = NormalizeCustomEquipment(CustomEquipment);
    private readonly ImmutableArray<CustomVitalState> _customVitals = NormalizeCustomVitals(CustomVitals);
    private readonly ImmutableArray<ActiveStatusState> _activeStatuses = ActiveStatuses.IsDefault ? ImmutableArray<ActiveStatusState>.Empty : ActiveStatuses;
    private readonly ImmutableArray<SpellState> _spells = Spells.IsDefault ? ImmutableArray<SpellState>.Empty : Spells;
    private readonly long _playedTicks = ValidateNonNegative(PlayedTicks, nameof(PlayedTicks));

    /// <summary>The durable document schema version.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The version is below 1 or newer than <see cref="CurrentSchemaVersion"/>.
    /// </exception>
    public int SchemaVersion
    {
        get => _schemaVersion;
        init => _schemaVersion = ValidateSchemaVersion(value);
    }

    /// <summary>The zone the character was last in.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public ZoneId Zone
    {
        get => _zone;
        init => _zone = RequireZone(value);
    }

    /// <summary>The map the character was last on.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public MapId Map
    {
        get => _map;
        init => _map = RequireMap(value);
    }

    /// <summary>The character's class.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public ContentId<ClassDefinition> ClassId
    {
        get => _classId;
        init => _classId = RequireClassId(value);
    }

    /// <summary>The character's level.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int Level
    {
        get => _level;
        init => _level = ValidateLevel(value);
    }

    /// <summary>The character's accumulated experience.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long Experience
    {
        get => _experience;
        init => _experience = ValidateNonNegative(value, nameof(Experience));
    }

    /// <summary>The unspent attribute points.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int StatPoints
    {
        get => _statPoints;
        init => _statPoints = ValidateNonNegative(value, nameof(StatPoints));
    }

    /// <summary>The current and maximum hit and magic points.</summary>
    /// <exception cref="ArgumentException">
    /// A maximum is negative or a current pool is outside <c>0..maximum</c>.
    /// </exception>
    public Vitals Vitals
    {
        get => _vitals;
        init => _vitals = ValidateVitals(value);
    }

    /// <summary>The character's display name.</summary>
    /// <exception cref="ArgumentException">The name is blank or longer than <see cref="MaxDisplayNameLength"/>.</exception>
    public string DisplayName
    {
        get => _displayName;
        init => _displayName = ValidateDisplayName(value);
    }

    /// <summary>The occupied or explicitly empty inventory slots.</summary>
    /// <exception cref="ArgumentException">
    /// A slot is out of range, inconsistent, or duplicated.
    /// </exception>
    public ImmutableArray<InventorySlotState> Inventory
    {
        get => _inventory;
        init => _inventory = NormalizeInventory(value);
    }

    /// <summary>The equipped or explicitly empty equipment slots.</summary>
    /// <exception cref="ArgumentException">
    /// A slot is undefined or duplicated.
    /// </exception>
    public ImmutableArray<EquipmentSlotState> Equipment
    {
        get => _equipment;
        init => _equipment = NormalizeEquipment(value);
    }

    /// <summary>The bound or unbound hotbar keys.</summary>
    /// <exception cref="ArgumentException">
    /// A slot is out of range or duplicated.
    /// </exception>
    public ImmutableArray<HotbarSlotState> Hotbar
    {
        get => _hotbar;
        init => _hotbar = NormalizeHotbar(value);
    }

    /// <summary>The accepted and finished quest entries, with their objective defeat counts.</summary>
    /// <exception cref="ArgumentException">
    /// A slot is out of range, a progress count is negative, or a slot appears more than once.
    /// </exception>
    public ImmutableArray<QuestSlotState> Quests
    {
        get => _quests;
        init => _quests = NormalizeQuests(value);
    }

    /// <summary>The durable party of the character, or <see langword="null"/> when none.</summary>
    /// <exception cref="ArgumentException">The value is <see cref="Guid.Empty"/>.</exception>
    public Guid? PartyId
    {
        get => _partyId;
        init => _partyId = ModelValidation.OptionalId(value, nameof(PartyId));
    }

    /// <summary>The chosen look definition identity, or <see langword="null"/> for the class fallback sprite.</summary>
    /// <exception cref="ArgumentException">The value is <see cref="Guid.Empty"/>.</exception>
    public Guid? LookId
    {
        get => _lookId;
        init => _lookId = ModelValidation.OptionalId(value, nameof(LookId));
    }

    /// <summary>The named, versioned module sections of the character.</summary>
    /// <exception cref="ArgumentException">
    /// A section has a blank name, an unsupported version, or a duplicate name.
    /// </exception>
    public ImmutableArray<ModuleSaveSection> Sections
    {
        get => _sections;
        init => _sections = NormalizeSections(value);
    }

    /// <summary>The allocated values of the game's content-defined stats, in key order.</summary>
    /// <exception cref="ArgumentException">A stat key is blank or appears more than once.</exception>
    public ImmutableArray<StatValueState> Stats
    {
        get => _stats;
        init => _stats = NormalizeStats(value);
    }

    /// <summary>The equipped items in content-defined equipment slots.</summary>
    /// <exception cref="ArgumentException">A slot key is blank or the same slot appears twice.</exception>
    public ImmutableArray<CustomEquipmentSlotState> CustomEquipment
    {
        get => _customEquipment;
        init => _customEquipment = NormalizeCustomEquipment(value);
    }

    /// <summary>The current values of the game's content-defined vital pools, in key order.</summary>
    /// <exception cref="ArgumentException">A vital key is blank or appears more than once.</exception>
    public ImmutableArray<CustomVitalState> CustomVitals
    {
        get => _customVitals;
        init => _customVitals = NormalizeCustomVitals(value);
    }

    /// <summary>Active status effects persisted across logout/login.</summary>
    public ImmutableArray<ActiveStatusState> ActiveStatuses
    {
        get => _activeStatuses;
        init => _activeStatuses = value.IsDefault ? ImmutableArray<ActiveStatusState>.Empty : value;
    }

    /// <summary>Known spells and what is left of their cooldowns.</summary>
    public ImmutableArray<SpellState> Spells
    {
        get => _spells;
        init => _spells = value.IsDefault ? ImmutableArray<SpellState>.Empty : value;
    }

    /// <summary>The total played time in authoritative ticks.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long PlayedTicks
    {
        get => _playedTicks;
        init => _playedTicks = ValidateNonNegative(value, nameof(PlayedTicks));
    }

    /// <summary>Returns <see langword="true"/> when the document uses the current schema version.</summary>
    public bool IsCurrentSchemaVersion => SchemaVersion == CurrentSchemaVersion;

    /// <summary>
    /// Compares two documents by content, including the slot arrays.
    /// </summary>
    /// <param name="other">The document to compare with.</param>
    /// <returns><see langword="true"/> when every durable field and slot is equal.</returns>
    /// <remarks>
    /// Record equality (<c>==</c>) compares <see cref="ImmutableArray{T}"/> values by reference, so it
    /// must never be used for dirty or skip-save checks. Use this method instead.
    /// </remarks>
    public bool ContentEquals(CharacterState? other) =>
        other is not null
        && SchemaVersion == other.SchemaVersion
        && Zone == other.Zone
        && Map == other.Map
        && Tile == other.Tile
        && World == other.World
        && Facing == other.Facing
        && ClassId == other.ClassId
        && string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal)
        && Level == other.Level
        && Experience == other.Experience
        && StatPoints == other.StatPoints
        && AllocatedStats == other.AllocatedStats
        && Vitals == other.Vitals
        && Inventory.SequenceEqual(other.Inventory)
        && Equipment.SequenceEqual(other.Equipment)
        && Hotbar.SequenceEqual(other.Hotbar)
        && Quests.SequenceEqual(other.Quests)
        && PartyId == other.PartyId
        && PlayedTicks == other.PlayedTicks
        && LastSeenAt == other.LastSeenAt
        && LookId == other.LookId
        && SectionsEqual(Sections, other.Sections)
        && StatsEqual(Stats, other.Stats)
        && CustomEquipmentEqual(CustomEquipment, other.CustomEquipment)
        && CustomVitalsEqual(CustomVitals, other.CustomVitals)
        && ActiveStatuses.SequenceEqual(other.ActiveStatuses)
        && Spells.SequenceEqual(other.Spells);

    private static bool CustomVitalsEqual(
        ImmutableArray<CustomVitalState> left,
        ImmutableArray<CustomVitalState> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CustomEquipmentEqual(
        ImmutableArray<CustomEquipmentSlotState> left,
        ImmutableArray<CustomEquipmentSlotState> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool StatsEqual(ImmutableArray<StatValueState> left, ImmutableArray<StatValueState> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SectionsEqual(ImmutableArray<ModuleSaveSection> left, ImmutableArray<ModuleSaveSection> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static ZoneId RequireZone(ZoneId value) =>
        value.IsEmpty
            ? throw new ArgumentException("A durable character state must name a zone.", nameof(Zone))
            : value;

    private static MapId RequireMap(MapId value) =>
        value.IsEmpty
            ? throw new ArgumentException("A durable character state must name a map.", nameof(Map))
            : value;

    private static int ValidateLevel(int value) =>
        value < 1
            ? throw new ArgumentOutOfRangeException(nameof(Level), value, "The character level must be at least 1.")
            : value;

    private static long ValidateNonNegative(long value, string parameterName) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(parameterName, value, "The value must not be negative.")
            : value;

    private static int ValidateNonNegative(int value, string parameterName) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(parameterName, value, "The value must not be negative.")
            : value;

    private static Vitals ValidateVitals(Vitals value)
    {
        if (value.MaxHp < 0 || value.MaxMp < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Vitals),
                value,
                "The maximum vitals must not be negative.");
        }

        if (value.Hp < 0 || value.Hp > value.MaxHp || value.Mp < 0 || value.Mp > value.MaxMp)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Vitals),
                value,
                "The current vitals must be within 0..maximum.");
        }

        return value;
    }

    private static ContentId<ClassDefinition> RequireClassId(ContentId<ClassDefinition> value) =>
        value.IsEmpty
            ? throw new ArgumentException("A durable character state must name a class.", nameof(ClassId))
            : value;

    private static int ValidateSchemaVersion(int value) =>
        value is < 1 or > CurrentSchemaVersion
            ? throw new ArgumentOutOfRangeException(
                nameof(SchemaVersion),
                value,
                $"The state schema version must be between 1 and {CurrentSchemaVersion}.")
            : value;

    private static string ValidateDisplayName(string value)
    {
        var text = ModelValidation.RequireText(value, nameof(DisplayName));
        return text.Length > MaxDisplayNameLength
            ? throw new ArgumentException(
                $"The display name must not exceed {MaxDisplayNameLength} characters.",
                nameof(DisplayName))
            : text;
    }

    private static ImmutableArray<InventorySlotState> NormalizeInventory(
        ImmutableArray<InventorySlotState> value)
    {
        var slots = value.IsDefault ? ImmutableArray<InventorySlotState>.Empty : value;
        var seen = new bool[InventorySlotState.Capacity];
        foreach (var slot in slots)
        {
            if (!slot.IsValid)
            {
                throw new ArgumentException(
                    $"Inventory slot {slot.Slot} is outside 0..{InventorySlotState.Capacity - 1} or carries an inconsistent amount.",
                    nameof(Inventory));
            }

            if (seen[slot.Slot])
            {
                throw new ArgumentException(
                    $"Inventory slot {slot.Slot} appears more than once.",
                    nameof(Inventory));
            }

            seen[slot.Slot] = true;
        }

        return slots;
    }

    private static ImmutableArray<EquipmentSlotState> NormalizeEquipment(
        ImmutableArray<EquipmentSlotState> value)
    {
        var slots = value.IsDefault ? ImmutableArray<EquipmentSlotState>.Empty : value;
        var seen = new bool[EquipmentSlotState.Capacity];
        foreach (var slot in slots)
        {
            if (!slot.IsValid || (int)slot.Slot >= EquipmentSlotState.Capacity)
            {
                throw new ArgumentException(
                    $"Equipment slot {slot.Slot} is not a defined equipment position.",
                    nameof(Equipment));
            }

            if (seen[(int)slot.Slot])
            {
                throw new ArgumentException(
                    $"Equipment slot {slot.Slot} appears more than once.",
                    nameof(Equipment));
            }

            seen[(int)slot.Slot] = true;
        }

        return slots;
    }

    private static ImmutableArray<QuestSlotState> NormalizeQuests(ImmutableArray<QuestSlotState> value)
    {
        var entries = value.IsDefault ? ImmutableArray<QuestSlotState>.Empty : value;
        var seen = new bool[QuestSlotState.Capacity];
        var normalized = ImmutableArray.CreateBuilder<QuestSlotState>(entries.Length);
        foreach (var entry in entries)
        {
            if (entry.Quest.IsEmpty)
            {
                // An empty identity is a hole, never a quest. Drop it instead of persisting nothing.
                continue;
            }

            if (!entry.IsValid)
            {
                throw new ArgumentException(
                    $"Quest slot {entry.Slot} is outside 0..{QuestSlotState.Capacity - 1} or carries a negative progress count.",
                    nameof(Quests));
            }

            if (seen[entry.Slot])
            {
                throw new ArgumentException(
                    $"Quest slot {entry.Slot} appears more than once.",
                    nameof(Quests));
            }

            seen[entry.Slot] = true;
            normalized.Add(entry);
        }

        return normalized.ToImmutable();
    }

    private static ImmutableArray<HotbarSlotState> NormalizeHotbar(ImmutableArray<HotbarSlotState> value)
    {
        var slots = value.IsDefault ? ImmutableArray<HotbarSlotState>.Empty : value;
        var seen = new bool[HotbarSlotState.Capacity];
        foreach (var slot in slots)
        {
            if (!slot.IsValid)
            {
                throw new ArgumentException(
                    $"Hotbar slot {slot.Slot} is outside 0..{HotbarSlotState.Capacity - 1}.",
                    nameof(Hotbar));
            }

            if (seen[slot.Slot])
            {
                throw new ArgumentException(
                    $"Hotbar slot {slot.Slot} appears more than once.",
                    nameof(Hotbar));
            }

            seen[slot.Slot] = true;
        }

        return slots;
    }

    private static ImmutableArray<ModuleSaveSection> NormalizeSections(ImmutableArray<ModuleSaveSection> value)
    {
        var sections = value.IsDefault ? ImmutableArray<ModuleSaveSection>.Empty : value;
        if (sections.IsEmpty)
        {
            return ImmutableArray<ModuleSaveSection>.Empty;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sorted = sections.ToArray();
        Array.Sort(sorted, static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        foreach (var section in sorted)
        {
            if (section is null)
            {
                throw new ArgumentException("A module save section cannot be null.", nameof(Sections));
            }

            if (!seen.Add(section.Name))
            {
                throw new ArgumentException(
                    $"The module save section '{section.Name}' appears more than once.",
                    nameof(Sections));
            }
        }

        return [.. sorted];
    }

    private static ImmutableArray<StatValueState> NormalizeStats(ImmutableArray<StatValueState> value)
    {
        var stats = value.IsDefault ? ImmutableArray<StatValueState>.Empty : value;
        if (stats.IsEmpty)
        {
            return ImmutableArray<StatValueState>.Empty;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sorted = stats.ToArray();
        Array.Sort(sorted, static (left, right) => string.CompareOrdinal(left.Key, right.Key));
        foreach (var stat in sorted)
        {
            if (stat is null)
            {
                throw new ArgumentException("A stat value cannot be null.", nameof(Stats));
            }

            if (!seen.Add(stat.Key))
            {
                throw new ArgumentException(
                    $"The stat key '{stat.Key}' appears more than once.",
                    nameof(Stats));
            }
        }

        return [.. sorted];
    }

    private static ImmutableArray<CustomVitalState> NormalizeCustomVitals(
        ImmutableArray<CustomVitalState> value)
    {
        var vitals = value.IsDefault ? ImmutableArray<CustomVitalState>.Empty : value;
        if (vitals.IsEmpty)
        {
            return ImmutableArray<CustomVitalState>.Empty;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sorted = vitals.ToArray();
        Array.Sort(sorted, static (left, right) => string.CompareOrdinal(left.Key, right.Key));
        foreach (var vital in sorted)
        {
            if (vital is null)
            {
                throw new ArgumentException("A vital value cannot be null.", nameof(CustomVitals));
            }

            if (!seen.Add(vital.Key))
            {
                throw new ArgumentException(
                    $"The vital key '{vital.Key}' appears more than once.",
                    nameof(CustomVitals));
            }
        }

        return [.. sorted];
    }

    private static ImmutableArray<CustomEquipmentSlotState> NormalizeCustomEquipment(
        ImmutableArray<CustomEquipmentSlotState> value)
    {
        var slots = value.IsDefault ? ImmutableArray<CustomEquipmentSlotState>.Empty : value;
        if (slots.IsEmpty)
        {
            return ImmutableArray<CustomEquipmentSlotState>.Empty;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sorted = slots.ToArray();
        Array.Sort(sorted, static (left, right) =>
        {
            var byKey = string.CompareOrdinal(left.SlotKey, right.SlotKey);
            return byKey != 0 ? byKey : left.Copy.CompareTo(right.Copy);
        });
        foreach (var slot in sorted)
        {
            if (slot is null)
            {
                throw new ArgumentException("A custom equipment slot cannot be null.", nameof(CustomEquipment));
            }

            var identity = slot.SlotKey + "#" + slot.Copy.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!seen.Add(identity))
            {
                throw new ArgumentException(
                    $"The custom equipment slot '{identity}' appears more than once.",
                    nameof(CustomEquipment));
            }
        }

        return [.. sorted];
    }
}
