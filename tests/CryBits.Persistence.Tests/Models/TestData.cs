using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;
using System.Collections.Immutable;

namespace CryBits.Persistence.Tests;

/// <summary>
/// Deterministic fixtures shared by the persistence tests.
/// </summary>
internal static class TestData
{
    /// <summary>The creation timestamp used by every fixture.</summary>
    public static readonly DateTimeOffset Created = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    /// <summary>A later timestamp used for updates and processing.</summary>
    public static readonly DateTimeOffset Updated = Created.AddMinutes(5);

    /// <summary>The owning account identity.</summary>
    public static readonly Guid AccountId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    /// <summary>A second account identity.</summary>
    public static readonly Guid OtherAccountId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <summary>The primary character identity.</summary>
    public static readonly Guid CharacterId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    /// <summary>A second character identity.</summary>
    public static readonly Guid OtherCharacterId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    /// <summary>A third character identity.</summary>
    public static readonly Guid ThirdCharacterId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    /// <summary>The party identity.</summary>
    public static readonly Guid PartyId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    /// <summary>The class identity.</summary>
    public static readonly ContentId<ClassDefinition> ClassId =
        new(Guid.Parse("77777777-7777-7777-7777-777777777777"));

    /// <summary>The item identity.</summary>
    public static readonly ContentId<ItemDefinition> ItemId =
        new(Guid.Parse("88888888-8888-8888-8888-888888888888"));

    /// <summary>The zone identity.</summary>
    public static readonly ZoneId Zone = new(Guid.Parse("99999999-9999-9999-9999-999999999999"));

    /// <summary>The map identity.</summary>
    public static readonly MapId Map = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

    /// <summary>The content revision identity.</summary>
    public static readonly ContentRevision Revision =
        new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));

    /// <summary>The content schema hash.</summary>
    public static readonly ContentHash SchemaHash = ContentHash.FromUtf8("schema-v1");

    /// <summary>The content manifest hash.</summary>
    public static readonly ContentHash ManifestHash = ContentHash.FromUtf8("manifest-v1");

    /// <summary>Creates a valid account.</summary>
    /// <param name="usernameNormalized">The normalized username.</param>
    /// <param name="usernameDisplay">The display username.</param>
    /// <param name="id">The account identity.</param>
    /// <param name="version">The optimistic version.</param>
    /// <param name="recoveryCodeHash">The optional recovery-code hash.</param>
    /// <param name="recoveryCodeScheme">The optional recovery-code scheme.</param>
    /// <param name="email">The optional email address.</param>
    /// <param name="passwordResetTokenHash">The optional reset-token hash.</param>
    /// <param name="passwordResetTokenScheme">The optional reset-token scheme.</param>
    /// <param name="passwordResetTokenExpiresAt">The optional reset-token expiry.</param>
    /// <returns>The account record.</returns>
    public static AccountRecord Account(
        string usernameNormalized = "alice",
        string usernameDisplay = "Alice",
        Guid? id = null,
        long version = 0,
        string? recoveryCodeHash = null,
        string? recoveryCodeScheme = null,
        string? email = null,
        string? passwordResetTokenHash = null,
        string? passwordResetTokenScheme = null,
        DateTimeOffset? passwordResetTokenExpiresAt = null) =>
        new(
            id ?? AccountId,
            usernameNormalized,
            usernameDisplay,
            "hash:alice",
            "bcrypt",
            1,
            1,
            version,
            Created,
            Created,
            recoveryCodeHash,
            recoveryCodeScheme,
            email,
            passwordResetTokenHash,
            passwordResetTokenScheme,
            passwordResetTokenExpiresAt);

    /// <summary>Creates a valid durable character document.</summary>
    /// <param name="schemaVersion">The document schema version.</param>
    /// <param name="partyId">The durable party, or <see langword="null"/>.</param>
    /// <param name="level">The character level.</param>
    /// <param name="inventory">The inventory slots, or <see langword="default"/> for the fixture set.</param>
    /// <param name="equipment">The equipment slots, or <see langword="default"/> for the fixture set.</param>
    /// <param name="hotbar">The hotbar slots, or <see langword="default"/> for the fixture set.</param>
    /// <param name="quests">The quest slots, or <see langword="default"/> for none.</param>
    /// <param name="displayName">The character display name.</param>
    /// <param name="lookId">The chosen look identity, or <see langword="null"/> for the fallback sprite.</param>
    /// <param name="sections">The module save sections, or <see langword="default"/> for none.</param>
    /// <returns>The character state.</returns>
    public static CharacterState State(
        int schemaVersion = CharacterState.CurrentSchemaVersion,
        Guid? partyId = null,
        int level = 5,
        ImmutableArray<InventorySlotState> inventory = default,
        ImmutableArray<EquipmentSlotState> equipment = default,
        ImmutableArray<HotbarSlotState> hotbar = default,
        ImmutableArray<QuestSlotState> quests = default,
        string displayName = "Aria",
        Guid? lookId = null,
        ImmutableArray<ModuleSaveSection> sections = default) =>
        new(
            schemaVersion,
            Zone,
            Map,
            new TilePosition(10, 20),
            new WorldPosition(320, 640),
            Direction.Down,
            ClassId,
            displayName,
            level,
            1234,
            3,
            new StatBlock(1, 2, 3, 4, 5),
            new Vitals(80, 40, 100, 50),
            inventory.IsDefault ? [new InventorySlotState(0, ItemId, 5)] : inventory,
            equipment.IsDefault ? [new EquipmentSlotState(EquipmentSlot.Weapon, ItemId)] : equipment,
            hotbar.IsDefault ? [new HotbarSlotState(1, ItemId)] : hotbar,
            quests.IsDefault ? [] : quests,
            partyId,
            900,
            Created,
            lookId,
            sections);

    /// <summary>Creates a valid character row.</summary>
    /// <param name="state">The document, or <see langword="null"/> for the fixture document.</param>
    /// <param name="version">The optimistic version.</param>
    /// <param name="nameNormalized">The normalized character name.</param>
    /// <param name="nameDisplay">The display character name.</param>
    /// <param name="id">The character identity.</param>
    /// <param name="accountId">The owning account.</param>
    /// <param name="updatedAt">The update timestamp.</param>
    /// <returns>The character record.</returns>
    public static CharacterRecord Character(
        CharacterState? state = null,
        long version = 0,
        string nameNormalized = "aria",
        string nameDisplay = "Aria",
        Guid? id = null,
        Guid? accountId = null,
        DateTimeOffset? updatedAt = null)
    {
        var document = state ?? State(displayName: nameDisplay);
        return new CharacterRecord(
            id ?? CharacterId,
            accountId ?? AccountId,
            nameNormalized,
            nameDisplay,
            document.ClassId,
            document,
            document.SchemaVersion,
            Revision,
            version,
            Created,
            updatedAt ?? Created,
            null);
    }

    /// <summary>Creates a valid party.</summary>
    /// <param name="id">The party identity.</param>
    /// <param name="leader">The leader identity, or <see langword="null"/> for the fixture leader.</param>
    /// <param name="members">The members, or <see langword="default"/> for the leader alone.</param>
    /// <param name="version">The optimistic version.</param>
    /// <returns>The party record.</returns>
    public static PartyRecord Party(
        Guid? id = null,
        Guid? leader = null,
        ImmutableArray<Guid> members = default,
        long version = 0)
    {
        var leaderId = leader ?? CharacterId;
        return new PartyRecord(
            id ?? PartyId,
            leaderId,
            Created,
            members.IsDefault ? [leaderId] : members,
            version);
    }

    /// <summary>Creates a valid content revision.</summary>
    /// <param name="id">The revision identity.</param>
    /// <param name="parentId">The parent revision, or <see langword="null"/>.</param>
    /// <param name="status">The revision status.</param>
    /// <param name="bundleUri">The bundle location.</param>
    /// <param name="promotedAt">The promotion timestamp, or <see langword="null"/>.</param>
    /// <returns>The content revision record.</returns>
    public static ContentRevisionRecord RevisionRecord(
        Guid? id = null,
        Guid? parentId = null,
        string status = ContentRevisionStatus.Draft,
        string bundleUri = "store://content/revision-1",
        DateTimeOffset? promotedAt = null) =>
        new(
            id ?? Revision.Value,
            parentId,
            status,
            SchemaHash,
            ManifestHash,
            bundleUri,
            AccountId,
            Created,
            promotedAt);

    /// <summary>Creates a pending outbox message.</summary>
    /// <param name="id">The message identity.</param>
    /// <param name="occurredAt">When the message occurred.</param>
    /// <param name="type">The message type.</param>
    /// <returns>The outbox message.</returns>
    public static OutboxMessage Outbox(
        Guid? id = null,
        DateTimeOffset? occurredAt = null,
        string type = "trade.committed") =>
        new(
            id ?? OtherCharacterId,
            type,
            "{\"trade\":1}",
            occurredAt ?? Created,
            null,
            0);
}
