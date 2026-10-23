using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies the character row identity, version token, and state schema linkage.</summary>
public sealed class CharacterRecordTests
{
    /// <summary>Construction preserves identity, ownership, and the durable document.</summary>
    [Fact]
    public void Construction_preserves_fields()
    {
        var state = TestData.State();
        var character = TestData.Character(state);

        Assert.Equal(TestData.CharacterId, character.Id);
        Assert.Equal(TestData.AccountId, character.AccountId);
        Assert.Equal("aria", character.NameNormalized);
        Assert.Equal("Aria", character.NameDisplay);
        Assert.Equal(TestData.ClassId, character.ClassId);
        Assert.Same(state, character.State);
        Assert.Equal(state.SchemaVersion, character.StateSchemaVersion);
        Assert.True(character.IsCurrentStateSchema);
        Assert.Equal(TestData.Revision, character.ContentRevision);
        Assert.Equal(0, character.Version);
        Assert.Equal(TestData.Created, character.CreatedAt);
        Assert.Null(character.LastSeenAt);
    }

    /// <summary>WithState replaces the document but leaves the version to the repository.</summary>
    [Fact]
    public void With_state_preserves_version_and_schema_version()
    {
        var original = TestData.Character();
        var nextState = original.State with { Level = 6 };
        var nextRevision = new ContentRevision(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));

        var updated = original.WithState(nextState, nextRevision, TestData.Updated, TestData.Updated);

        Assert.NotSame(original, updated);
        Assert.Equal(0, original.Version);
        Assert.Equal(5, original.State.Level);
        Assert.Equal(0, updated.Version);
        Assert.Equal(6, updated.State.Level);
        Assert.Equal(nextState.SchemaVersion, updated.StateSchemaVersion);
        Assert.Equal(CharacterState.CurrentSchemaVersion, updated.StateSchemaVersion);
        Assert.Equal(nextRevision, updated.ContentRevision);
        Assert.Equal(TestData.Updated, updated.UpdatedAt);
        Assert.Equal(TestData.Updated, updated.LastSeenAt);
        Assert.Equal(TestData.Updated, updated.State.LastSeenAt);
        Assert.Equal(TestData.Created, updated.CreatedAt);
    }

    /// <summary>Repeated document replacements never touch the version or schema version.</summary>
    [Fact]
    public void Repeated_with_state_calls_keep_the_schema_version()
    {
        var character = TestData.Character();

        for (var expected = 0; expected < 3; expected++)
        {
            character = character.WithState(
                character.State with { Level = character.State.Level + 1 },
                TestData.Revision,
                TestData.Updated,
                null);

            Assert.Equal(0, character.Version);
            Assert.Equal(CharacterState.CurrentSchemaVersion, character.StateSchemaVersion);
            Assert.Equal(CharacterState.CurrentSchemaVersion, character.State.SchemaVersion);
        }
    }

    /// <summary>A row may not be given a newer document schema than this build understands.</summary>
    [Fact]
    public void A_newer_state_schema_is_rejected_even_through_with()
    {
        var character = TestData.Character();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            character with { State = character.State with { SchemaVersion = CharacterState.CurrentSchemaVersion + 1 } });
        Assert.Throws<ArgumentException>(() =>
            character with { StateSchemaVersion = CharacterState.CurrentSchemaVersion + 1 });
    }

    /// <summary>The row class and display name must agree with the durable document.</summary>
    [Fact]
    public void Row_and_document_identity_fields_must_match()
    {
        var character = TestData.Character();
        var otherClass = new ContentId<ClassDefinition>(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));
        var otherState = character.State with { ClassId = otherClass, DisplayName = "Other" };

        Assert.Throws<ArgumentException>(() => character with { ClassId = otherClass });
        Assert.Throws<ArgumentException>(() => character with { NameDisplay = "Other" });

        var derived = character with { State = otherState };
        Assert.Equal(otherClass, derived.ClassId);
        Assert.Equal("Other", derived.NameDisplay);

        Assert.Throws<ArgumentException>(() =>
            new CharacterRecord(
                TestData.CharacterId,
                TestData.AccountId,
                "aria",
                "Other",
                otherClass,
                character.State,
                1,
                TestData.Revision,
                0,
                TestData.Created,
                TestData.Created,
                null));
    }

    /// <summary>WithState derives the row identity fields from the replacement document.</summary>
    [Fact]
    public void With_state_derives_the_row_identity_fields()
    {
        var character = TestData.Character();
        var otherClass = new ContentId<ClassDefinition>(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));
        var nextState = character.State with { ClassId = otherClass, DisplayName = "Aria II" };

        var updated = character.WithState(nextState, TestData.Revision, TestData.Updated, null);

        Assert.Equal(otherClass, updated.ClassId);
        Assert.Equal("Aria II", updated.NameDisplay);
        Assert.Equal("Aria II", updated.State.DisplayName);
        Assert.Equal(0, updated.Version);
    }

    /// <summary>The party reference is reconciled from the authoritative membership record.</summary>
    [Fact]
    public void Party_reference_is_reconciled_from_the_party_record()
    {
        var character = TestData.Character();
        var party = TestData.Party(members: [TestData.CharacterId]);

        Assert.False(character.IsPartyConsistentWith(party));
        Assert.True(character.WithParty(party).IsPartyConsistentWith(party));
        Assert.Equal(TestData.PartyId, character.WithParty(party).State.PartyId);
        Assert.True(character.WithParty(party).WithParty(null).IsPartyConsistentWith(null));
        Assert.Equal(0, character.WithParty(party).Version);
    }

    /// <summary>A null last-seen argument keeps the document timestamp on both copies.</summary>
    [Fact]
    public void With_state_null_last_seen_mirrors_the_document_value()
    {
        var character = TestData.Character();
        var state = character.State with { LastSeenAt = TestData.Updated };

        var updated = character.WithState(state, TestData.Revision, TestData.Updated, null);

        Assert.Equal(TestData.Updated, updated.LastSeenAt);
        Assert.Equal(TestData.Updated, updated.State.LastSeenAt);
    }

    /// <summary>Party reconciliation rejects a party the character is not a member of.</summary>
    [Fact]
    public void With_party_rejects_a_party_the_character_is_not_in()
    {
        var other = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var party = TestData.Party(leader: other, members: [other]);
        var state = TestData.State() with { PartyId = party.Id };
        var character = TestData.Character(state);

        Assert.False(character.IsPartyConsistentWith(party));
        Assert.Throws<ArgumentException>(() => character.WithParty(party));
    }

    /// <summary>The row may not claim a schema version that differs from its document.</summary>
    [Fact]
    public void State_schema_version_must_match_the_document()
    {
        var state = TestData.State();
        var character = TestData.Character(state);

        Assert.Throws<ArgumentException>(() =>
            character with { StateSchemaVersion = CharacterState.CurrentSchemaVersion + 1 });
        Assert.Throws<ArgumentException>(() =>
            new CharacterRecord(
                TestData.CharacterId,
                TestData.AccountId,
                "aria",
                "Aria",
                TestData.ClassId,
                state,
                0,
                TestData.Revision,
                0,
                TestData.Created,
                TestData.Created,
                null));
    }

    /// <summary>Identity, name, class, revision, and version shape are validated.</summary>
    [Fact]
    public void Invalid_shape_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => TestData.Character(id: Guid.Empty));
        Assert.Throws<ArgumentException>(() => TestData.Character(accountId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => TestData.Character(nameNormalized: " "));
        Assert.Throws<ArgumentException>(() => TestData.Character(nameDisplay: ""));
        Assert.Throws<ArgumentNullException>(() => TestData.Character() with { State = null! });
        Assert.Throws<ArgumentException>(() => TestData.Character() with { ClassId = ContentId<ClassDefinition>.Empty });
        Assert.Throws<ArgumentException>(() => TestData.Character() with { ContentRevision = ContentRevision.Empty });
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.Character(version: -1));
    }
}
