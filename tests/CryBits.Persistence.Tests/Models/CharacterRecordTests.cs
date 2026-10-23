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

    /// <summary>An update produces the next version and keeps the document schema version.</summary>
    [Fact]
    public void With_state_increments_version_and_preserves_schema_version()
    {
        var original = TestData.Character();
        var nextState = original.State with { Level = 6 };
        var nextRevision = new ContentRevision(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));

        var updated = original.WithState(nextState, nextRevision, TestData.Updated, TestData.Updated);

        Assert.NotSame(original, updated);
        Assert.Equal(0, original.Version);
        Assert.Equal(5, original.State.Level);
        Assert.Equal(1, updated.Version);
        Assert.Equal(6, updated.State.Level);
        Assert.Equal(nextState.SchemaVersion, updated.StateSchemaVersion);
        Assert.Equal(CharacterState.CurrentSchemaVersion, updated.StateSchemaVersion);
        Assert.Equal(nextRevision, updated.ContentRevision);
        Assert.Equal(TestData.Updated, updated.UpdatedAt);
        Assert.Equal(TestData.Updated, updated.LastSeenAt);
        Assert.Equal(TestData.Created, updated.CreatedAt);
    }

    /// <summary>Repeated updates keep incrementing the token without touching the schema version.</summary>
    [Fact]
    public void Repeated_updates_keep_the_schema_version()
    {
        var character = TestData.Character();

        for (var expected = 0; expected < 3; expected++)
        {
            character = character.WithState(
                character.State with { Level = character.State.Level + 1 },
                TestData.Revision,
                TestData.Updated,
                null);

            Assert.Equal(expected + 1, character.Version);
            Assert.Equal(CharacterState.CurrentSchemaVersion, character.StateSchemaVersion);
            Assert.Equal(CharacterState.CurrentSchemaVersion, character.State.SchemaVersion);
        }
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
