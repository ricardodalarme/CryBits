namespace CryBits.Persistence.EntityFrameworkCore.Json;

/// <summary>
/// The version 1 durable character document.
/// </summary>
/// <remarks>
/// <para>
/// This DTO is the storage format, not the engine model: it exists so a future schema can migrate an
/// older document without touching <see cref="Models.CharacterState"/>. Every enum is stored as its
/// stable name, never as a number, so reordering an engine enum can never corrupt a saved character.
/// </para>
/// <para>
/// The document is serialized by a source-generated <see cref="CharacterStateJsonContext"/>; no
/// reflection-based serializer runs at runtime.
/// </para>
/// </remarks>
/// <param name="SchemaVersion">The durable document schema version.</param>
/// <param name="Zone">The zone identity.</param>
/// <param name="Map">The map identity.</param>
/// <param name="TileX">The tile X coordinate.</param>
/// <param name="TileY">The tile Y coordinate.</param>
/// <param name="WorldX">The world X position in sub-tile units.</param>
/// <param name="WorldY">The world Y position in sub-tile units.</param>
/// <param name="Facing">The stable <see cref="Core.Math.Direction"/> name.</param>
/// <param name="ClassId">The class identity.</param>
/// <param name="DisplayName">The character display name.</param>
/// <param name="Level">The character level.</param>
/// <param name="Experience">The accumulated experience.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="AllocatedStats">The spent attribute points.</param>
/// <param name="Vitals">The current and maximum hit and magic points.</param>
/// <param name="Inventory">The inventory slots.</param>
/// <param name="Equipment">The equipment slots.</param>
/// <param name="Hotbar">The hotbar bindings.</param>
/// <param name="PartyId">The durable party, or <see langword="null"/>.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative last-seen timestamp.</param>
internal sealed record CharacterStateDocumentV1(
    int SchemaVersion,
    Guid Zone,
    Guid Map,
    int TileX,
    int TileY,
    int WorldX,
    int WorldY,
    string Facing,
    Guid ClassId,
    string DisplayName,
    int Level,
    long Experience,
    int StatPoints,
    StatDocument AllocatedStats,
    VitalsDocument Vitals,
    InventorySlotDocument[] Inventory,
    EquipmentSlotDocument[] Equipment,
    HotbarSlotDocument[] Hotbar,
    Guid? PartyId,
    long PlayedTicks,
    DateTimeOffset LastSeenAt);

/// <summary>The storage shape of a stat block.</summary>
/// <param name="Strength">Physical power.</param>
/// <param name="Endurance">Physical resilience.</param>
/// <param name="Intelligence">Magical power and knowledge.</param>
/// <param name="Agility">Speed and precision.</param>
/// <param name="Will">Mental resilience and magical defense.</param>
internal sealed record StatDocument(
    int Strength,
    int Endurance,
    int Intelligence,
    int Agility,
    int Will);

/// <summary>The storage shape of a hit and magic point pool.</summary>
/// <param name="Hp">Current hit points.</param>
/// <param name="Mp">Current magic points.</param>
/// <param name="MaxHp">Maximum hit points.</param>
/// <param name="MaxMp">Maximum magic points.</param>
internal sealed record VitalsDocument(int Hp, int Mp, int MaxHp, int MaxMp);

/// <summary>The storage shape of one inventory slot.</summary>
/// <param name="Slot">The zero-based slot index.</param>
/// <param name="Item">The item identity, or the empty identity.</param>
/// <param name="Amount">The stack size.</param>
internal sealed record InventorySlotDocument(int Slot, Guid Item, int Amount);

/// <summary>
/// The version 2 durable character document, adding the accepted quest log.
/// </summary>
/// <remarks>
/// The version 1 document remains readable through <see cref="CharacterStateDocumentV1"/> and migrates to
/// version 2 with an empty quest log. Serialization writes version 2 for a current character state and
/// version 1 only for a legacy document that carries no quests.
/// </remarks>
/// <param name="SchemaVersion">The durable document schema version.</param>
/// <param name="Zone">The zone identity.</param>
/// <param name="Map">The map identity.</param>
/// <param name="TileX">The tile X coordinate.</param>
/// <param name="TileY">The tile Y coordinate.</param>
/// <param name="WorldX">The world X position in sub-tile units.</param>
/// <param name="WorldY">The world Y position in sub-tile units.</param>
/// <param name="Facing">The stable <see cref="Core.Math.Direction"/> name.</param>
/// <param name="ClassId">The class identity.</param>
/// <param name="DisplayName">The character display name.</param>
/// <param name="Level">The character level.</param>
/// <param name="Experience">The accumulated experience.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="AllocatedStats">The spent attribute points.</param>
/// <param name="Vitals">The current and maximum hit and magic points.</param>
/// <param name="Inventory">The inventory slots.</param>
/// <param name="Equipment">The equipment slots.</param>
/// <param name="Hotbar">The hotbar bindings.</param>
/// <param name="Quests">The accepted and finished quest slots.</param>
/// <param name="PartyId">The durable party, or <see langword="null"/>.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative last-seen timestamp.</param>
internal sealed record CharacterStateDocumentV2(
    int SchemaVersion,
    Guid Zone,
    Guid Map,
    int TileX,
    int TileY,
    int WorldX,
    int WorldY,
    string Facing,
    Guid ClassId,
    string DisplayName,
    int Level,
    long Experience,
    int StatPoints,
    StatDocument AllocatedStats,
    VitalsDocument Vitals,
    InventorySlotDocument[] Inventory,
    EquipmentSlotDocument[] Equipment,
    HotbarSlotDocument[] Hotbar,
    QuestSlotDocument[] Quests,
    Guid? PartyId,
    long PlayedTicks,
    DateTimeOffset LastSeenAt);

/// <summary>
/// The version 3 durable character document, adding the chosen look identity.
/// </summary>
/// <remarks>
/// A version 1 or version 2 document migrates to version 3 with no look, keeping the class fallback
/// sprite for saves made before looks existed.
/// </remarks>
/// <param name="SchemaVersion">The durable document schema version.</param>
/// <param name="Zone">The zone identity.</param>
/// <param name="Map">The map identity.</param>
/// <param name="TileX">The tile X coordinate.</param>
/// <param name="TileY">The tile Y coordinate.</param>
/// <param name="WorldX">The world X position in sub-tile units.</param>
/// <param name="WorldY">The world Y position in sub-tile units.</param>
/// <param name="Facing">The stable <see cref="Core.Math.Direction"/> name.</param>
/// <param name="ClassId">The class identity.</param>
/// <param name="DisplayName">The character display name.</param>
/// <param name="Level">The character level.</param>
/// <param name="Experience">The accumulated experience.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="AllocatedStats">The spent attribute points.</param>
/// <param name="Vitals">The current and maximum hit and magic points.</param>
/// <param name="Inventory">The inventory slots.</param>
/// <param name="Equipment">The equipment slots.</param>
/// <param name="Hotbar">The hotbar bindings.</param>
/// <param name="Quests">The accepted and finished quest slots.</param>
/// <param name="PartyId">The durable party, or <see langword="null"/>.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative last-seen timestamp.</param>
/// <param name="LookId">The chosen look identity, or <see langword="null"/> for the class fallback sprite.</param>
internal sealed record CharacterStateDocumentV3(
    int SchemaVersion,
    Guid Zone,
    Guid Map,
    int TileX,
    int TileY,
    int WorldX,
    int WorldY,
    string Facing,
    Guid ClassId,
    string DisplayName,
    int Level,
    long Experience,
    int StatPoints,
    StatDocument AllocatedStats,
    VitalsDocument Vitals,
    InventorySlotDocument[] Inventory,
    EquipmentSlotDocument[] Equipment,
    HotbarSlotDocument[] Hotbar,
    QuestSlotDocument[] Quests,
    Guid? PartyId,
    long PlayedTicks,
    DateTimeOffset LastSeenAt,
    Guid? LookId);

/// <summary>
/// The version 4 durable character document, adding named module save sections.
/// </summary>
/// <remarks>
/// A version 1, 2 or 3 document migrates to version 4 with no module sections. Every section is stored by
/// name, so an unknown section (a module that was removed) survives a load and a save unchanged.
/// </remarks>
/// <param name="SchemaVersion">The durable document schema version.</param>
/// <param name="Zone">The zone identity.</param>
/// <param name="Map">The map identity.</param>
/// <param name="TileX">The tile X coordinate.</param>
/// <param name="TileY">The tile Y coordinate.</param>
/// <param name="WorldX">The world X position in sub-tile units.</param>
/// <param name="WorldY">The world Y position in sub-tile units.</param>
/// <param name="Facing">The stable <see cref="Core.Math.Direction"/> name.</param>
/// <param name="ClassId">The class identity.</param>
/// <param name="DisplayName">The character display name.</param>
/// <param name="Level">The character level.</param>
/// <param name="Experience">The accumulated experience.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="AllocatedStats">The spent attribute points.</param>
/// <param name="Vitals">The current and maximum hit and magic points.</param>
/// <param name="Inventory">The inventory slots.</param>
/// <param name="Equipment">The equipment slots.</param>
/// <param name="Hotbar">The hotbar bindings.</param>
/// <param name="Quests">The accepted and finished quest slots.</param>
/// <param name="PartyId">The durable party, or <see langword="null"/>.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative last-seen timestamp.</param>
/// <param name="LookId">The chosen look identity, or <see langword="null"/> for the class fallback sprite.</param>
/// <param name="Sections">The named module save sections.</param>
/// <param name="Stats">The allocated values of content-defined stats, by key.</param>
/// <param name="CustomEquipment">The occupied content-defined equipment slots.</param>
internal sealed record CharacterStateDocumentV4(
    int SchemaVersion,
    Guid Zone,
    Guid Map,
    int TileX,
    int TileY,
    int WorldX,
    int WorldY,
    string Facing,
    Guid ClassId,
    string DisplayName,
    int Level,
    long Experience,
    int StatPoints,
    StatDocument AllocatedStats,
    VitalsDocument Vitals,
    InventorySlotDocument[] Inventory,
    EquipmentSlotDocument[] Equipment,
    HotbarSlotDocument[] Hotbar,
    QuestSlotDocument[] Quests,
    Guid? PartyId,
    long PlayedTicks,
    DateTimeOffset LastSeenAt,
    Guid? LookId,
    ModuleSectionDocument[] Sections,
    NamedStatDocument[]? Stats,
    CustomEquipmentSlotDocument[]? CustomEquipment);

/// <summary>
/// The version 5 durable character document, adding the game's content-defined vital pools.
/// </summary>
/// <remarks>
/// A version 1 to 4 document migrates to version 5 with no custom vital values; the spawner starts each
/// defined vital at its content starting amount. A saved key the loaded content no longer defines is
/// preserved in the durable document and ignored at spawn.
/// </remarks>
/// <param name="SchemaVersion">The durable document schema version.</param>
/// <param name="Zone">The zone identity.</param>
/// <param name="Map">The map identity.</param>
/// <param name="TileX">The tile X coordinate.</param>
/// <param name="TileY">The tile Y coordinate.</param>
/// <param name="WorldX">The world X position in sub-tile units.</param>
/// <param name="WorldY">The world Y position in sub-tile units.</param>
/// <param name="Facing">The stable <see cref="Core.Math.Direction"/> name.</param>
/// <param name="ClassId">The class identity.</param>
/// <param name="DisplayName">The character display name.</param>
/// <param name="Level">The character level.</param>
/// <param name="Experience">The accumulated experience.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="AllocatedStats">The spent attribute points.</param>
/// <param name="Vitals">The current and maximum hit and magic points.</param>
/// <param name="Inventory">The inventory slots.</param>
/// <param name="Equipment">The equipment slots.</param>
/// <param name="Hotbar">The hotbar bindings.</param>
/// <param name="Quests">The accepted and finished quest slots.</param>
/// <param name="PartyId">The durable party, or <see langword="null"/>.</param>
/// <param name="PlayedTicks">The total played time in authoritative ticks.</param>
/// <param name="LastSeenAt">The authoritative last-seen timestamp.</param>
/// <param name="LookId">The chosen look identity, or <see langword="null"/> for the class fallback sprite.</param>
/// <param name="Sections">The named module save sections.</param>
/// <param name="Stats">The allocated values of content-defined stats, by key.</param>
/// <param name="CustomEquipment">The occupied content-defined equipment slots.</param>
/// <param name="CustomVitals">The current values of content-defined vital pools, by key.</param>
/// <param name="ActiveStatuses">Active status effects persisted across logout/login, or null when absent.</param>
/// <param name="Spells">Known spells, or null when none.</param>
internal sealed record CharacterStateDocumentV5(
    int SchemaVersion,
    Guid Zone,
    Guid Map,
    int TileX,
    int TileY,
    int WorldX,
    int WorldY,
    string Facing,
    Guid ClassId,
    string DisplayName,
    int Level,
    long Experience,
    int StatPoints,
    StatDocument AllocatedStats,
    VitalsDocument Vitals,
    InventorySlotDocument[] Inventory,
    EquipmentSlotDocument[] Equipment,
    HotbarSlotDocument[] Hotbar,
    QuestSlotDocument[] Quests,
    Guid? PartyId,
    long PlayedTicks,
    DateTimeOffset LastSeenAt,
    Guid? LookId,
    ModuleSectionDocument[] Sections,
    NamedStatDocument[]? Stats,
    CustomEquipmentSlotDocument[]? CustomEquipment,
    NamedVitalDocument[]? CustomVitals,
    ActiveStatusDocument[]? ActiveStatuses = null,
    SpellDocument[]? Spells = null);

/// <summary>The storage shape of one persisted active status effect.</summary>
/// <param name="Key">The stable status definition key.</param>
/// <param name="Caster">The caster's durable identity, or empty.</param>
/// <param name="RemainingTicks">Remaining duration in simulation ticks (0 = permanent).</param>
/// <param name="ShieldRemaining">Remaining absorptive shield hit points.</param>
/// <param name="Stacks">Stack count (1..99).</param>
/// <param name="CountsOffline">Whether remaining time decreases while logged out.</param>
internal sealed record ActiveStatusDocument(
    string Key,
    Guid Caster,
    long RemainingTicks,
    int ShieldRemaining,
    byte Stacks,
    bool CountsOffline);

/// <summary>The storage shape of one content-defined vital value.</summary>
/// <param name="Key">The stable vital key.</param>
/// <param name="Value">The current value of the pool.</param>
internal sealed record NamedVitalDocument(string Key, int Value);

/// <summary>The storage shape of one content-defined equipment slot.</summary>
/// <param name="SlotKey">The stable slot key.</param>
/// <param name="Copy">The zero-based copy index.</param>
/// <param name="Item">The equipped item identity.</param>
internal sealed record CustomEquipmentSlotDocument(string SlotKey, int Copy, Guid Item);

/// <summary>The storage shape of one content-defined stat value.</summary>
/// <param name="Key">The stable stat key.</param>
/// <param name="Value">The allocated points.</param>
internal sealed record NamedStatDocument(string Key, int Value);

/// <summary>The storage shape of one named module save section.</summary>
/// <param name="Name">The component name the section belongs to.</param>
/// <param name="Version">The section format version.</param>
/// <param name="Data">The serialized section payload.</param>
internal sealed record ModuleSectionDocument(string Name, int Version, string Data);

/// <summary>The storage shape of one equipment slot.</summary>
/// <param name="Slot">The stable <see cref="Content.Definitions.EquipmentSlot"/> name.</param>
/// <param name="Item">The equipped item identity, or the empty identity.</param>
internal sealed record EquipmentSlotDocument(string Slot, Guid Item);

/// <summary>The storage shape of one hotbar binding.</summary>
/// <param name="Slot">The zero-based hotbar slot index.</param>
/// <param name="Item">The bound item identity, or the empty identity.</param>
/// <param name="Spell">Whether the identity is a spell; absent in documents written before spells.</param>
internal sealed record HotbarSlotDocument(
    int Slot,
    Guid Item,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Spell = false);

/// <summary>The storage shape of one accepted or finished quest slot.</summary>
/// <param name="Slot">The zero-based quest slot index.</param>
/// <param name="Quest">The quest identity.</param>
/// <param name="Kills0">Defeats counted for the first objective.</param>
/// <param name="Kills1">Defeats counted for the second objective.</param>
/// <param name="Kills2">Defeats counted for the third objective.</param>
/// <param name="Kills3">Defeats counted for the fourth objective.</param>
/// <param name="Done">Whether the quest was handed in.</param>
internal sealed record QuestSlotDocument(
    int Slot,
    Guid Quest,
    int Kills0,
    int Kills1,
    int Kills2,
    int Kills3,
    bool Done);

/// <summary>The storage shape of one known spell.</summary>
/// <param name="Spell">The spell definition identity.</param>
/// <param name="CooldownTicks">Ticks left before it can be cast again.</param>
internal sealed record SpellDocument(Guid Spell, long CooldownTicks);
