using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Persistence.Models;

/// <summary>
/// The durable character row: identity, ownership, the versioned state document, and its optimistic
/// concurrency token.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="NameNormalized"/> is globally unique; <see cref="NameDisplay"/> keeps the original
/// spelling. <see cref="Version"/> is the optimistic concurrency token: a repository update takes the
/// expected version and stores <c>Version + 1</c>, so a stale writer fails with
/// <c>persistence.conflict</c> instead of overwriting newer state.
/// </para>
/// <para>
/// <see cref="StateSchemaVersion"/> must equal <see cref="CharacterState.SchemaVersion"/> so a row can
/// never claim a document version that differs from the document it carries.
/// </para>
/// </remarks>
/// <param name="Id">The character identity.</param>
/// <param name="AccountId">The owning account.</param>
/// <param name="NameNormalized">The unique, normalized character name.</param>
/// <param name="NameDisplay">The character name spelling shown in game.</param>
/// <param name="ClassId">The character's class at the row level.</param>
/// <param name="State">The durable character document.</param>
/// <param name="StateSchemaVersion">The schema version of <paramref name="State"/>.</param>
/// <param name="ContentRevision">The content revision the state was written against.</param>
/// <param name="Version">The optimistic concurrency token.</param>
/// <param name="CreatedAt">When the character was created.</param>
/// <param name="UpdatedAt">When the character row was last written.</param>
/// <param name="LastSeenAt">When the character was last seen, or <see langword="null"/> when never.</param>
public sealed record CharacterRecord(
    Guid Id,
    Guid AccountId,
    string NameNormalized,
    string NameDisplay,
    ContentId<ClassDefinition> ClassId,
    CharacterState State,
    int StateSchemaVersion,
    ContentRevision ContentRevision,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastSeenAt)
{
    private readonly Guid _id = ModelValidation.RequireId(Id, nameof(Id));
    private readonly Guid _accountId = ModelValidation.RequireId(AccountId, nameof(AccountId));
    private readonly string _nameNormalized = ModelValidation.RequireText(NameNormalized, nameof(NameNormalized));
    private readonly string _nameDisplay = ModelValidation.RequireText(NameDisplay, nameof(NameDisplay));
    private readonly ContentId<ClassDefinition> _classId = RequireClassId(ClassId);
    private readonly CharacterState _state = State ?? throw new ArgumentNullException(nameof(State));
    private readonly int _stateSchemaVersion = ValidateStateSchemaVersion(StateSchemaVersion, State);
    private readonly ContentRevision _contentRevision = RequireContentRevision(ContentRevision);
    private readonly long _version = ValidateVersion(Version);

    /// <summary>The character identity.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid Id
    {
        get => _id;
        init => _id = ModelValidation.RequireId(value, nameof(Id));
    }

    /// <summary>The owning account.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid AccountId
    {
        get => _accountId;
        init => _accountId = ModelValidation.RequireId(value, nameof(AccountId));
    }

    /// <summary>The unique, normalized character name.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string NameNormalized
    {
        get => _nameNormalized;
        init => _nameNormalized = ModelValidation.RequireText(value, nameof(NameNormalized));
    }

    /// <summary>The character name spelling shown in game.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string NameDisplay
    {
        get => _nameDisplay;
        init => _nameDisplay = ModelValidation.RequireText(value, nameof(NameDisplay));
    }

    /// <summary>The character's class at the row level.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public ContentId<ClassDefinition> ClassId
    {
        get => _classId;
        init => _classId = RequireClassId(value);
    }

    /// <summary>The durable character document.</summary>
    /// <exception cref="ArgumentNullException">The document is <see langword="null"/>.</exception>
    public CharacterState State
    {
        get => _state;
        init => _state = value ?? throw new ArgumentNullException(nameof(State));
    }

    /// <summary>The schema version of <see cref="State"/>.</summary>
    /// <exception cref="ArgumentException">The value differs from <see cref="CharacterState.SchemaVersion"/>.</exception>
    public int StateSchemaVersion
    {
        get => _stateSchemaVersion;
        init => _stateSchemaVersion = ValidateStateSchemaVersion(value, State);
    }

    /// <summary>The content revision the state was written against.</summary>
    /// <exception cref="ArgumentException">The revision is empty.</exception>
    public ContentRevision ContentRevision
    {
        get => _contentRevision;
        init => _contentRevision = RequireContentRevision(value);
    }

    /// <summary>The optimistic concurrency token.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long Version
    {
        get => _version;
        init => _version = ValidateVersion(value);
    }

    private static ContentId<ClassDefinition> RequireClassId(ContentId<ClassDefinition> value) =>
        value.IsEmpty
            ? throw new ArgumentException("A durable character must name a class.", nameof(ClassId))
            : value;

    private static ContentRevision RequireContentRevision(ContentRevision value) =>
        value.IsEmpty
            ? throw new ArgumentException("A durable character must record a content revision.", nameof(ContentRevision))
            : value;

    private static int ValidateStateSchemaVersion(int value, CharacterState state) =>
        value != state.SchemaVersion
            ? throw new ArgumentException(
                "The row state schema version must match the state document schema version.",
                nameof(StateSchemaVersion))
            : value;

    private static long ValidateVersion(long value) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(nameof(Version), value, "The version must not be negative.")
            : value;

    /// <summary>Returns <see langword="true"/> when the row uses the current state schema version.</summary>
    public bool IsCurrentStateSchema => StateSchemaVersion == CharacterState.CurrentSchemaVersion;

    /// <summary>Produces the record an update writes: the new state with the next version.</summary>
    /// <param name="state">The new durable document.</param>
    /// <param name="contentRevision">The content revision the new state was written against.</param>
    /// <param name="updatedAt">When the row is written.</param>
    /// <param name="lastSeenAt">When the character was last seen, or <see langword="null"/>.</param>
    /// <returns>A new record with <see cref="Version"/> incremented by one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public CharacterRecord WithState(
        CharacterState state,
        ContentRevision contentRevision,
        DateTimeOffset updatedAt,
        DateTimeOffset? lastSeenAt)
    {
        ArgumentNullException.ThrowIfNull(state);

        return this with
        {
            State = state,
            StateSchemaVersion = state.SchemaVersion,
            ContentRevision = contentRevision,
            Version = checked(Version + 1),
            UpdatedAt = updatedAt,
            LastSeenAt = lastSeenAt,
        };
    }
}
