using CryBits.Core.Ids;

namespace CryBits.Client.Session;

/// <summary>
/// The outcome of one client command. Expected failures, such as a wrong password or a lost connection,
/// travel in the value with a message a player may see.
/// </summary>
public sealed class ClientCommandResult
{
    private ClientCommandResult(bool succeeded, string? error, string? recoveryCode)
    {
        Succeeded = succeeded;
        Error = error;
        RecoveryCode = recoveryCode;
    }

    /// <summary>Returns <see langword="true"/> when the command completed.</summary>
    public bool Succeeded { get; }

    /// <summary>The player-safe failure message, or <see langword="null"/> on success.</summary>
    public string? Error { get; }

    /// <summary>The one-time recovery code returned by account creation, or <see langword="null"/>.</summary>
    public string? RecoveryCode { get; }

    /// <summary>Creates a successful result.</summary>
    /// <param name="recoveryCode">The one-time recovery code, when the command returns one.</param>
    /// <returns>The result.</returns>
    public static ClientCommandResult Ok(string? recoveryCode = null) => new(true, null, recoveryCode);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The player-safe message.</param>
    /// <returns>The result.</returns>
    public static ClientCommandResult Fail(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new ClientCommandResult(false, error, null);
    }
}

/// <summary>One character of the account.</summary>
/// <param name="Id">The stable character identity.</param>
/// <param name="Name">The display name.</param>
/// <param name="Level">The level.</param>
/// <param name="ClassId">The class definition identity.</param>
public sealed record CharacterSummary(string Id, string Name, int Level, string ClassId);

/// <summary>The characters of the account, or why they could not be listed.</summary>
/// <param name="Characters">The characters.</param>
/// <param name="Error">The player-safe failure, or <see langword="null"/>.</param>
public sealed record CharacterListResult(IReadOnlyList<CharacterSummary> Characters, string? Error)
{
    /// <summary>Returns whether the list was read.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Creates a successful result.</summary>
    /// <param name="characters">The characters.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Ok(IReadOnlyList<CharacterSummary> characters) => new(characters, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The player-safe message.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Fail(string error) => new([], error);
}

/// <summary>The account and session actions the screens perform.</summary>
public interface IClientSessionCommands
{
    /// <summary>Connects and authenticates.</summary>
    Task<ClientCommandResult> LoginAsync(string username, string password, CancellationToken cancellationToken = default);

    /// <summary>Creates an account. A session that cannot do it yet says so.</summary>
    Task<ClientCommandResult> RegisterAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail("This server cannot create accounts yet."));

    /// <summary>Creates an account with an invite code on an invite-only server.</summary>
    Task<ClientCommandResult> RegisterAsync(
        string username,
        string password,
        string? inviteCode,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail("This server cannot create accounts yet."));

    /// <summary>Lists the account's characters.</summary>
    Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates a character.</summary>
    Task<ClientCommandResult> CreateCharacterAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Deletes a character.</summary>
    Task<ClientCommandResult> DeleteCharacterAsync(string characterId, CancellationToken cancellationToken = default);

    /// <summary>Enters the game with a character.</summary>
    Task<ClientCommandResult> SelectCharacterAsync(string characterId, CancellationToken cancellationToken = default);

    /// <summary>Sends a chat line to nearby players.</summary>
    Task<ClientCommandResult> SendChatAsync(string message, CancellationToken cancellationToken = default);

    /// <summary>Drops the connection and connects again.</summary>
    Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes the connection.</summary>
    Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default);
}

/// <summary>The local player's identity as character select resolved it.</summary>
public sealed class ClientUiLocalPlayer
{
    /// <summary>The durable identity, or <see cref="EntityKey.Empty"/> before a character is chosen.</summary>
    public EntityKey Key { get; set; }

    /// <summary>The display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The level.</summary>
    public int Level { get; set; } = 1;

    /// <summary>The class definition identity, or empty.</summary>
    public string ClassId { get; set; } = string.Empty;
}
