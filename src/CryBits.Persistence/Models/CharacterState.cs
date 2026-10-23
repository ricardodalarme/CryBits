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
/// <param name="PartyId">The durable party of the character, or <see langword="null"/> when none.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative timestamp of the last save.</param>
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
    Guid? PartyId,
    long PlayedTicks,
    DateTimeOffset LastSeenAt)
{
    /// <summary>The document schema version this build writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The maximum display-name length accepted by the durable document.</summary>
    public const int MaxDisplayNameLength = 64;

    private readonly int _schemaVersion = ValidateSchemaVersion(SchemaVersion);
    private readonly ContentId<ClassDefinition> _classId = RequireClassId(ClassId);
    private readonly string _displayName = ValidateDisplayName(DisplayName);
    private readonly ImmutableArray<InventorySlotState> _inventory = NormalizeInventory(Inventory);
    private readonly ImmutableArray<EquipmentSlotState> _equipment = NormalizeEquipment(Equipment);
    private readonly ImmutableArray<HotbarSlotState> _hotbar = NormalizeHotbar(Hotbar);
    private readonly Guid? _partyId = ModelValidation.OptionalId(PartyId, nameof(PartyId));

    /// <summary>The durable document schema version.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The version is below 1 or newer than <see cref="CurrentSchemaVersion"/>.
    /// </exception>
    public int SchemaVersion
    {
        get => _schemaVersion;
        init => _schemaVersion = ValidateSchemaVersion(value);
    }

    /// <summary>The character's class.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public ContentId<ClassDefinition> ClassId
    {
        get => _classId;
        init => _classId = RequireClassId(value);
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

    /// <summary>The durable party of the character, or <see langword="null"/> when none.</summary>
    /// <exception cref="ArgumentException">The value is <see cref="Guid.Empty"/>.</exception>
    public Guid? PartyId
    {
        get => _partyId;
        init => _partyId = ModelValidation.OptionalId(value, nameof(PartyId));
    }

    /// <summary>Returns <see langword="true"/> when the document uses the current schema version.</summary>
    public bool IsCurrentSchemaVersion => SchemaVersion == CurrentSchemaVersion;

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
}
