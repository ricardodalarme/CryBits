using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Persistence.Models;

/// <summary>
/// What is stored for one character beyond its identity: where it is, the goods it holds, and one named
/// section per saved component.
/// </summary>
/// <remarks>
/// <para>
/// Goods stay typed because item history, restore and trades edit them. Everything else is a section that
/// the component wrote and versions itself, so this type names no feature.
/// </para>
/// <para>
/// The document is immutable value data with no serialization attribute. Slot collections are bounded by
/// <see cref="InventorySlotState.Capacity"/> and <see cref="EquipmentSlotState.Capacity"/>. Default arrays
/// normalize to empty, slot indices never repeat, and an empty reference uses the typed identity's
/// <c>Empty</c> value.
/// </para>
/// </remarks>
/// <param name="Zone">The zone the character was last in.</param>
/// <param name="Map">The map the character was last on.</param>
/// <param name="World">The character's last world position in sub-tile units.</param>
/// <param name="Facing">The character's last facing direction.</param>
/// <param name="ClassId">The character's class.</param>
/// <param name="DisplayName">The character's display name.</param>
/// <param name="Level">The level, a copy of what the progression section holds.</param>
/// <param name="Inventory">The occupied or explicitly empty inventory slots.</param>
/// <param name="Equipment">The equipped or explicitly empty built-in equipment slots.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative timestamp of the last save.</param>
/// <param name="Sections">The named, versioned sections of the character.</param>
/// <param name="CustomEquipment">The equipped items in content-defined equipment slots.</param>
/// <param name="Owed">Items the character is owed, such as a dropped stack still on the ground.</param>
/// <param name="Floor">The floor the character stood on: the ground, or a bridge.</param>
public sealed record CharacterState(
    ZoneId Zone,
    MapId Map,
    WorldPosition World,
    Direction Facing,
    ContentId<ClassDefinition> ClassId,
    string DisplayName,
    int Level,
    ImmutableArray<InventorySlotState> Inventory,
    ImmutableArray<EquipmentSlotState> Equipment,
    long PlayedTicks,
    DateTimeOffset LastSeenAt,
    ImmutableArray<ModuleSaveSection> Sections = default,
    ImmutableArray<CustomEquipmentSlotState> CustomEquipment = default,
    ImmutableArray<OwedItemState> Owed = default,
    int Floor = 0)
{
    /// <summary>The maximum display-name length accepted by the durable document.</summary>
    public const int MaxDisplayNameLength = 64;

    private readonly ZoneId _zone = RequireZone(Zone);
    private readonly MapId _map = RequireMap(Map);
    private readonly ContentId<ClassDefinition> _classId = RequireClassId(ClassId);
    private readonly string _displayName = ValidateDisplayName(DisplayName);
    private readonly int _level = ValidateLevel(Level);
    private readonly ImmutableArray<InventorySlotState> _inventory = NormalizeInventory(Inventory);
    private readonly ImmutableArray<EquipmentSlotState> _equipment = NormalizeEquipment(Equipment);
    private readonly ImmutableArray<ModuleSaveSection> _sections = NormalizeSections(Sections);
    private readonly ImmutableArray<CustomEquipmentSlotState> _customEquipment = NormalizeCustomEquipment(CustomEquipment);
    private readonly ImmutableArray<OwedItemState> _owed = Owed.IsDefault ? [] : Owed;
    private readonly long _playedTicks = ValidateNonNegative(PlayedTicks, nameof(PlayedTicks));

    /// <summary>The tile of <see cref="World"/>.</summary>
    public TilePosition Tile => World.ToTile();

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

    /// <summary>The named, versioned module sections of the character.</summary>
    /// <exception cref="ArgumentException">
    /// A section has a blank name, an unsupported version, or a duplicate name.
    /// </exception>
    public ImmutableArray<ModuleSaveSection> Sections
    {
        get => _sections;
        init => _sections = NormalizeSections(value);
    }

    /// <summary>The equipped items in content-defined equipment slots.</summary>
    /// <exception cref="ArgumentException">A slot key is blank or the same slot appears twice.</exception>
    public ImmutableArray<CustomEquipmentSlotState> CustomEquipment
    {
        get => _customEquipment;
        init => _customEquipment = NormalizeCustomEquipment(value);
    }

    /// <summary>Items the character is owed.</summary>
    public ImmutableArray<OwedItemState> Owed
    {
        get => _owed;
        init => _owed = value.IsDefault ? [] : value;
    }

    /// <summary>The total played time in authoritative ticks.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long PlayedTicks
    {
        get => _playedTicks;
        init => _playedTicks = ValidateNonNegative(value, nameof(PlayedTicks));
    }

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
        && Zone == other.Zone
        && Map == other.Map
        && World == other.World
        && Facing == other.Facing
        && Floor == other.Floor
        && ClassId == other.ClassId
        && string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal)
        && Level == other.Level
        && Inventory.SequenceEqual(other.Inventory)
        && Equipment.SequenceEqual(other.Equipment)
        && PlayedTicks == other.PlayedTicks
        && LastSeenAt == other.LastSeenAt
        && Sections.SequenceEqual(other.Sections)
        && CustomEquipment.SequenceEqual(other.CustomEquipment)
        && Owed.SequenceEqual(other.Owed);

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

    private static ContentId<ClassDefinition> RequireClassId(ContentId<ClassDefinition> value) =>
        value.IsEmpty
            ? throw new ArgumentException("A durable character state must name a class.", nameof(ClassId))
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
