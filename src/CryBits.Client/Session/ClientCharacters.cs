using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Startup;
using CryBits.Core.Ids;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;

namespace CryBits.Client.Session;

/// <summary>The characters of the signed-in account, and entering the game with one.</summary>
public sealed class ClientCharacters
{
    private readonly ClientLink _link;
    private readonly ClientSession _session;
    private readonly ClientRuntime _runtime;
    private readonly ClientUiLocalPlayer _localPlayer;
    private readonly ClientCompositionOptions _options;
    private readonly IContentSnapshotLoader _content;
    private readonly ContentCache _cache;
    private readonly ActiveContent _activeContent;
    private readonly ClientReplication _replication;
    private readonly List<AccountCharacter> _characters = [];

    internal ClientCharacters(
        ClientLink link,
        ClientSession session,
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ClientCompositionOptions options,
        IContentSnapshotLoader content,
        ContentCache cache,
        ActiveContent activeContent,
        ClientReplication replication)
    {
        _link = link;
        _session = session;
        _runtime = runtime;
        _localPlayer = localPlayer;
        _options = options;
        _content = content;
        _cache = cache;
        _activeContent = activeContent;
        _replication = replication;
    }

    /// <summary>The active content revision, or empty before the first load.</summary>
    public ContentRevision ContentRevision { get; private set; } = ContentRevision.Empty;

    /// <summary>The staff login confirmation waiting for the player, or <see langword="null"/> when none is.</summary>
    public StaffLoginPending? PendingStaffLogin { get; private set; }

    /// <summary>Lists the account's characters.</summary>
    public Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default)
    {
        if (_session.State < ClientSessionState.CharacterSelect)
        {
            return Task.FromResult(CharacterListResult.Fail("Authenticate before requesting characters."));
        }

        return Task.FromResult(CharacterListResult.Ok([.. _characters]));
    }

    /// <summary>Creates a character.</summary>
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        CancellationToken cancellationToken = default) =>
        CreateCharacterAsync(name, Guid.Empty, cancellationToken);

    /// <summary>Creates a character of one class.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="classId">The class definition, or <see cref="Guid.Empty"/> for the game's default.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the server refused.</returns>
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        Guid classId,
        CancellationToken cancellationToken = default) =>
        CreateCharacterAsync(name, classId, Guid.Empty, cancellationToken);

    /// <summary>Creates a character of one class with a look the class offers.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="classId">The class definition, or <see cref="Guid.Empty"/> for the game's default.</param>
    /// <param name="lookId">The look definition, or <see cref="Guid.Empty"/> for the class's first offered look.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the server refused.</returns>
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        Guid classId,
        Guid lookId,
        CancellationToken cancellationToken = default) =>
        ChangeCharactersAsync(
            MessageIds.CreateCharacter,
            new CreateCharacter(name, classId, lookId),
            cancellationToken);

    /// <summary>Deletes a character.</summary>
    public Task<ClientCommandResult> DeleteCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default) =>
        Guid.TryParse(characterId, out Guid id)
            ? ChangeCharactersAsync(MessageIds.DeleteCharacter, new DeleteCharacter(id), cancellationToken)
            : Task.FromResult(ClientCommandResult.Fail("Select a character to delete."));

    private async Task<ClientCommandResult> ChangeCharactersAsync<T>(
        ushort messageId,
        T request,
        CancellationToken cancellationToken)
        where T : struct
    {
        if (_link.Handshake is null || _session.State != ClientSessionState.CharacterSelect)
        {
            return ClientCommandResult.Fail("Authenticate before changing characters.");
        }

        try
        {
            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(messageId, request, deadline.Token).ConfigureAwait(false);
            CharacterList list = await _link.ReadAsync<CharacterList>(MessageIds.CharacterList, deadline.Token)
                .ConfigureAwait(false);
            _link.Handshake.ReplaceCharacters([.. list.Characters.Select(static character => character.CharacterId)]);
            Read(list.Characters);
            return list.ErrorCode == 0
                ? ClientCommandResult.Ok()
                : ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)list.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>Enters the game with a character.</summary>
    public async Task<ClientCommandResult> SelectCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default)
    {
        if (_link.Handshake is null
            || _session.State != ClientSessionState.CharacterSelect
            || !Guid.TryParse(characterId, out Guid id))
        {
            return ClientCommandResult.Fail("Select a character after authenticating.");
        }

        if (_session.Fire(ClientSessionEvent.CharacterChosen, _link.Now).Terminated)
        {
            return ClientCommandResult.Fail("The session closed before character selection.");
        }

        try
        {
            using var deadline = _link.CreateDeadline(cancellationToken);

            HandshakeStep select = _link.Handshake.SubmitSelectCharacter(
                new SelectCharacter(id),
                _link.Now,
                _link.HandshakeDeadline);
            ClientLink.EnsureAccepted(select, "the character selection was refused");

            await _link.SendAsync(MessageIds.SelectCharacter, new SelectCharacter(id), deadline.Token)
                .ConfigureAwait(false);

            ClientInboundFrame frame = await _link.ReceiveFrameAsync(deadline.Token).ConfigureAwait(false);
            if (frame.MessageId == MessageIds.StaffLoginChallenge
                && MessageRegistry.TryRead(frame.MessageId, frame.Payload.Span, out object? challenge)
                && challenge is StaffLoginChallenge staff)
            {
                PendingStaffLogin = new StaffLoginPending(id.ToString("D"), staff.RoleName);
                return ClientCommandResult.Fail("Staff login confirmation is required.");
            }

            if (frame.MessageId != MessageIds.ContentManifest
                || !MessageRegistry.TryRead(frame.MessageId, frame.Payload.Span, out object? decoded)
                || decoded is not ContentManifest manifest)
            {
                throw new ClientProtocolException("The server did not answer the character selection with a content manifest.");
            }

            return await CompleteSelectionAsync(manifest, id, deadline, cancellationToken).ConfigureAwait(false);
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>Confirms the extra login step of the selected staff character and enters the game.</summary>
    /// <param name="cancellationToken">Cancels the confirmation.</param>
    /// <returns>Success, or why the entry failed.</returns>
    public async Task<ClientCommandResult> ConfirmStaffLoginAsync(CancellationToken cancellationToken = default)
    {
        if (_link.Handshake is null
            || _session.State != ClientSessionState.LoadingContent
            || PendingStaffLogin is not { } pending
            || !Guid.TryParse(pending.CharacterId, out Guid id))
        {
            return ClientCommandResult.Fail("Select a character after authenticating.");
        }

        try
        {
            PendingStaffLogin = null;
            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(
                    MessageIds.StaffLoginConfirm,
                    new StaffLoginConfirm(id),
                    deadline.Token)
                .ConfigureAwait(false);
            ContentManifest manifest = await _link.ReadAsync<ContentManifest>(MessageIds.ContentManifest, deadline.Token)
                .ConfigureAwait(false);
            return await CompleteSelectionAsync(manifest, id, deadline, cancellationToken).ConfigureAwait(false);
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    private async Task<ClientCommandResult> CompleteSelectionAsync(
        ContentManifest manifest,
        Guid id,
        CancellationTokenSource deadline,
        CancellationToken cancellationToken)
    {
        HandshakeStep accepted = _link.Handshake!.AcceptContentManifest(
            manifest,
            _link.Now,
            _link.HandshakeDeadline);
        ClientLink.EnsureAccepted(accepted, "the content manifest was refused");

        ContentRevision revision = new(manifest.ContentRevision);

        // Stage before the download so the cache pins the revision while its blobs arrive; a
        // budget-pressure store must not evict the set the switch is about to activate (ADR-042).
        _cache.Stage(revision);

        ContentSnapshotLoadResult loaded = await _content.LoadAsync(revision, cancellationToken)
            .ConfigureAwait(false);
        if (!loaded.Success || loaded.Snapshot is null)
        {
            _cache.DiscardStaged();
            return ClientCommandResult.Fail(
                "The announced content revision could not be loaded: " + loaded.Error);
        }

        if (!_cache.TryRead(revision, loaded.BundleHash, out _))
        {
            _cache.DiscardStaged();
            return ClientCommandResult.Fail(
                "The content cache does not hold the verified bundle the server announced.");
        }

        ContentCacheResult activation = _cache.ActivateStaged();
        if (!activation.Success)
        {
            return ClientCommandResult.Fail(
                "The content revision could not be activated: " + activation.Status);
        }

        _activeContent.Activate(loaded.Snapshot);

        Guid zone = manifest.ZoneId != Guid.Empty ? manifest.ZoneId : _options.Connection.ZoneId;

        _replication.EnterZone(zone);
        ContentRevision = revision;

        if (_session.Fire(ClientSessionEvent.ContentLoaded, _link.Now).Terminated)
        {
            return ClientCommandResult.Fail("The session closed while content was loading.");
        }

        HandshakeStep ready = _link.Handshake.SubmitZoneReady(
            new ZoneReady(zone, revision.Value),
            _link.Now,
            _link.HandshakeDeadline);
        ClientLink.EnsureAccepted(ready, "the zone readiness was refused");

        await _link.SendAsync(MessageIds.ZoneReady, new ZoneReady(zone, revision.Value), deadline.Token)
            .ConfigureAwait(false);

        if (_session.Fire(ClientSessionEvent.ZoneEntered, _link.Now).Terminated)
        {
            return ClientCommandResult.Fail("The session closed on zone entry.");
        }

        // A character's entity key is its character identity, which is how the replica names the player.
        _localPlayer.Key = new EntityKey(id);
        _runtime.SetLocalPlayer(_localPlayer.Key);
        AccountCharacter? selected = _characters.Find(character =>
            string.Equals(character.Id, id.ToString("D"), StringComparison.OrdinalIgnoreCase));
        if (selected is not null)
        {
            _localPlayer.Name = selected.Name;
            _localPlayer.Level = selected.Level;
            _localPlayer.ClassId = selected.ClassId;
        }

        _replication.Start();
        return ClientCommandResult.Ok();
    }

    internal void Read(IEnumerable<CryBits.Networking.Messages.CharacterSummary> characters)
    {
        _characters.Clear();
        foreach (CryBits.Networking.Messages.CharacterSummary character in characters)
        {
            if (character.CharacterId != Guid.Empty)
            {
                _characters.Add(
                    new AccountCharacter(
                        character.CharacterId.ToString("D"),
                        character.Name,
                        character.Level,
                        character.ClassId.ToString("D"),
                        character.LookId,
                        character.Equipment));
            }
        }
    }

    internal void Forget()
    {
        _characters.Clear();
        ContentRevision = ContentRevision.Empty;
        PendingStaffLogin = null;
    }
}

/// <summary>A selected staff character waiting for the player's extra login confirmation.</summary>
/// <param name="CharacterId">The selected character identity.</param>
/// <param name="RoleName">The localized staff role name the player enters as.</param>
public sealed record StaffLoginPending(string CharacterId, string RoleName);
