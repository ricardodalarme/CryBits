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
/// never claim a document version that differs from the document it carries. Assigning
/// <see cref="State"/> derives the schema version, <see cref="ClassId"/>, and <see cref="NameDisplay"/>
/// from the document, so the row and document can never disagree.
/// </para>
/// <para>
/// <see cref="LastSeenAt"/> is authoritative on the row. <see cref="WithState"/> mirrors a supplied
/// timestamp into the document; a provider must write both values in the same update.
/// <see cref="PartyRecord"/> is authoritative for membership, so the state <see cref="CharacterState.PartyId"/>
/// is reconciled through <see cref="WithParty"/> in the same unit of work that changes membership.
/// </para>
/// <para>
/// The record owns no version transition: <see cref="WithState"/> replaces the document but leaves
/// <see cref="Version"/> untouched. The repository owns the increment and returns the stored record
/// with <c>Version + 1</c>.
/// </para>
/// <para>
/// <see cref="CharacterState"/> contains immutable arrays, whose record equality is reference-based.
/// Never use <c>==</c> for dirty or skip-save checks; compare content explicitly.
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
    private readonly CharacterState _state = State ?? throw new ArgumentNullException(nameof(State));
    private readonly string _nameDisplay = ValidateDisplayName(NameDisplay, State);
    private readonly ContentId<ClassDefinition> _classId = RequireClassId(ClassId, State);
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
    /// <exception cref="ArgumentException">
    /// The value is blank or does not match <see cref="CharacterState.DisplayName"/>.
    /// </exception>
    public string NameDisplay
    {
        get => _nameDisplay;
        init
        {
            var name = ModelValidation.RequireText(value, nameof(NameDisplay));
            if (_state is not null && !string.Equals(_state.DisplayName, name, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "The row display name must match the state document display name.",
                    nameof(NameDisplay));
            }

            _nameDisplay = name;
        }
    }

    /// <summary>The character's class at the row level.</summary>
    /// <exception cref="ArgumentException">
    /// The identity is empty or does not match <see cref="CharacterState.ClassId"/>.
    /// </exception>
    public ContentId<ClassDefinition> ClassId
    {
        get => _classId;
        init
        {
            var classId = RequireClassId(value);
            if (_state is not null && _state.ClassId != classId)
            {
                throw new ArgumentException(
                    "The row class must match the state document class.",
                    nameof(ClassId));
            }

            _classId = classId;
        }
    }

    /// <summary>The durable character document.</summary>
    /// <remarks>
    /// Assigning the document also derives <see cref="StateSchemaVersion"/>, <see cref="ClassId"/>, and
    /// <see cref="NameDisplay"/>, so a <c>with</c> expression cannot leave the row describing a
    /// different document.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The document is <see langword="null"/>.</exception>
    public CharacterState State
    {
        get => _state;
        init
        {
            var state = value ?? throw new ArgumentNullException(nameof(State));
            _state = state;
            _stateSchemaVersion = state.SchemaVersion;
            _classId = state.ClassId;
            _nameDisplay = state.DisplayName;
        }
    }

    /// <summary>The schema version of <see cref="State"/>. Derived from the document on assignment.</summary>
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

    private static ContentId<ClassDefinition> RequireClassId(
        ContentId<ClassDefinition> value,
        CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var classId = RequireClassId(value);
        return state.ClassId == classId
            ? classId
            : throw new ArgumentException(
                "The row class must match the state document class.",
                nameof(ClassId));
    }

    private static string ValidateDisplayName(string value, CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var name = ModelValidation.RequireText(value, nameof(NameDisplay));
        return string.Equals(state.DisplayName, name, StringComparison.Ordinal)
            ? name
            : throw new ArgumentException(
                "The row display name must match the state document display name.",
                nameof(NameDisplay));
    }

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

    /// <summary>
    /// Produces the record an update writes: the new document and content revision at the current
    /// version.
    /// </summary>
    /// <param name="state">The new durable document.</param>
    /// <param name="contentRevision">The content revision the new state was written against.</param>
    /// <param name="updatedAt">When the row is written.</param>
    /// <param name="lastSeenAt">The authoritative last-seen timestamp, or <see langword="null"/> to keep the document value.</param>
    /// <returns>
    /// A new record with the replacement document. <see cref="Version"/> is deliberately unchanged;
    /// the repository owns the optimistic increment and returns the stored record.
    /// </returns>
    /// <remarks>
    /// When <paramref name="lastSeenAt"/> is supplied it is authoritative on the row and is mirrored
    /// into the document, so the two never disagree after a save.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public CharacterRecord WithState(
        CharacterState state,
        ContentRevision contentRevision,
        DateTimeOffset updatedAt,
        DateTimeOffset? lastSeenAt)
    {
        ArgumentNullException.ThrowIfNull(state);

        var effectiveLastSeenAt = lastSeenAt ?? state.LastSeenAt;
        var document = state with { LastSeenAt = effectiveLastSeenAt };

        return this with
        {
            State = document,
            ContentRevision = contentRevision,
            UpdatedAt = updatedAt,
            LastSeenAt = effectiveLastSeenAt,
        };
    }

    /// <summary>Returns <see langword="true"/> when the state references the given party, if any.</summary>
    /// <param name="party">The authoritative party, or <see langword="null"/> when the character has none.</param>
    /// <returns><see langword="true"/> when <see cref="CharacterState.PartyId"/> agrees with the party.</returns>
    /// <remarks>Membership itself is authoritative on <see cref="PartyRecord"/>, never on the document.</remarks>
    public bool IsPartyConsistentWith(PartyRecord? party) =>
        State.PartyId == party?.Id && (party is null || party.IsMember(Id));

    /// <summary>Reconciles the document party reference with the authoritative party record.</summary>
    /// <param name="party">The authoritative party, or <see langword="null"/> when the character has none.</param>
    /// <returns>The same record when it already agrees, otherwise a record with the reconciled document.</returns>
    /// <remarks>
    /// The version is unchanged: reconciliation is part of the membership unit of work that the
    /// repository persists, not a separate optimistic update.
    /// </remarks>
    public CharacterRecord WithParty(PartyRecord? party)
    {
        if (party is not null && !party.IsMember(Id))
        {
            throw new ArgumentException(
                "The character must be a member of the party it references.",
                nameof(party));
        }

        var partyId = party?.Id;
        return State.PartyId == partyId
            ? this
            : this with { State = State with { PartyId = partyId } };
    }
}
