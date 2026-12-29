using CryBits.Content.Catalogs;
using CryBits.Core.Results;
using CryBits.Networking.Messages;

namespace CryBits.Server.Accounts.Characters;

/// <summary>Lists characters and applies the player's creation and deletion changes.</summary>
public sealed class CharacterChanges
{
    private readonly ICharacterService _characters;

    /// <summary>Creates the change service over the character lifecycle.</summary>
    /// <param name="characters">The off-tick character lifecycle service.</param>
    public CharacterChanges(ICharacterService characters)
    {
        _characters = characters ?? throw new ArgumentNullException(nameof(characters));
    }

    /// <summary>Lists an account's characters and builds their wire rows.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="content">The pinned content, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The list, or a stable failure.</returns>
    public async Task<Result<CharacterListSnapshot>> ListAsync(
        Guid accountId,
        ContentSnapshot? content,
        CancellationToken cancellationToken = default
    )
    {
        var listed = await _characters.ListAsync(accountId, cancellationToken).ConfigureAwait(false);
        return listed.IsFailure
            ? Result<CharacterListSnapshot>.Fail(listed.Error)
            : Result<CharacterListSnapshot>.Ok(CharacterListSnapshot.Of(listed.Value, content, AccountError.None));
    }

    /// <summary>Creates a character and returns the refreshed list with any refusal.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="create">The creation request.</param>
    /// <param name="content">The live content that validates the character, or <see langword="null"/>.</param>
    /// <param name="listContent">The content that shows the refreshed list, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The refreshed list, or a stable failure.</returns>
    public async Task<Result<CharacterListSnapshot>> CreateAsync(
        Guid accountId,
        CreateCharacter create,
        ContentSnapshot? content,
        ContentSnapshot? listContent,
        CancellationToken cancellationToken = default
    )
    {
        CreateCharacterRequest? request = null;
        var refusal = AccountError.UnknownClass;
        if (content is not null)
        {
            refusal = NewCharacter.TryCreate(content, create.ClassId, create.Name, create.LookId, out request);
        }

        if (refusal != AccountError.None || request is null)
        {
            return await ListWithErrorAsync(
                    accountId,
                    listContent,
                    refusal == AccountError.None ? AccountError.UnknownClass : refusal,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        var created = await _characters.CreateAsync(accountId, request, cancellationToken).ConfigureAwait(false);
        var error = created.IsSuccess
            ? AccountError.None
            : created.Error.Code switch
            {
                CharacterErrors.InvalidName => AccountError.InvalidName,
                CharacterErrors.NameTaken => AccountError.NameTaken,
                CharacterErrors.TooMany => AccountError.TooManyCharacters,
                _ => AccountError.Internal,
            };
        return await ListWithErrorAsync(accountId, listContent, error, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes one character and returns the refreshed list with any refusal.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="characterId">The character to delete.</param>
    /// <param name="content">The pinned content, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The refreshed list, or a stable failure.</returns>
    public async Task<Result<CharacterListSnapshot>> DeleteAsync(
        Guid accountId,
        Guid characterId,
        ContentSnapshot? content,
        CancellationToken cancellationToken = default
    )
    {
        var deleted = await _characters.DeleteAsync(accountId, characterId, cancellationToken).ConfigureAwait(false);
        var error = deleted.IsSuccess
            ? AccountError.None
            : deleted.Error.Code switch
            {
                CharacterErrors.NotFound or CharacterErrors.NotOwned => AccountError.CharacterNotFound,
                CharacterErrors.InUse => AccountError.CharacterInUse,
                _ => AccountError.Internal,
            };
        return await ListWithErrorAsync(accountId, content, error, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<CharacterListSnapshot>> ListWithErrorAsync(
        Guid accountId,
        ContentSnapshot? content,
        AccountError error,
        CancellationToken cancellationToken
    )
    {
        var listed = await _characters.ListAsync(accountId, cancellationToken).ConfigureAwait(false);
        return listed.IsFailure
            ? Result<CharacterListSnapshot>.Fail(listed.Error)
            : Result<CharacterListSnapshot>.Ok(CharacterListSnapshot.Of(listed.Value, content, error));
    }
}
