using CryBits.Core.Ids;
using CryBits.Networking.Messages;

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

/// <summary>The outcome of requesting a password reset.</summary>
/// <param name="Succeeded">Whether the request was accepted.</param>
/// <param name="Error">The player-safe failure, or <see langword="null"/>.</param>
/// <param name="ResetToken">The single-use reset token for the recovery-code path, or <see langword="null"/>.</param>
/// <param name="NewRecoveryCode">The rotated recovery code, or <see langword="null"/>.</param>
public sealed record ClientPasswordResetRequest(
    bool Succeeded,
    string? Error,
    string? ResetToken,
    string? NewRecoveryCode)
{
    /// <summary>Creates a successful result.</summary>
    /// <param name="resetToken">The reset token, when the server returned one.</param>
    /// <param name="newRecoveryCode">The rotated recovery code, when the server returned one.</param>
    /// <returns>The result.</returns>
    public static ClientPasswordResetRequest Ok(string? resetToken, string? newRecoveryCode) =>
        new(true, null, resetToken, newRecoveryCode);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The player-safe message.</param>
    /// <returns>The result.</returns>
    public static ClientPasswordResetRequest Fail(string error) => new(false, error, null, null);

    /// <summary>Writes the outcome and redacts the reset token and recovery code.</summary>
    /// <param name="builder">The record text builder.</param>
    /// <returns>Always <see langword="true"/> so the base record prints its suffix.</returns>
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Succeeded = ");
        builder.Append(Succeeded);
        builder.Append(", Error = ");
        builder.Append(Error ?? "(null)");
        builder.Append(", ResetToken = ***, NewRecoveryCode = ***");
        return true;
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
        RegisterAsync(username, password, string.Empty, cancellationToken);

    /// <summary>Creates an account with an optional recovery email address.</summary>
    /// <param name="username">The account name: letters, digits and underscores.</param>
    /// <param name="password">The password, at least eight characters.</param>
    /// <param name="email">An optional recovery email address, or blank for none.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the server refused.</returns>
    Task<ClientCommandResult> RegisterAsync(
        string username,
        string password,
        string email,
        CancellationToken cancellationToken = default) =>
        RegisterAsync(username, password, cancellationToken);

    /// <summary>Lists the account's characters.</summary>
    Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default);

    /// <summary>Requests a password reset token with a recovery code, or by email when the code is blank.</summary>
    Task<ClientPasswordResetRequest> RequestPasswordResetAsync(
        string username,
        string? recoveryCode,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientPasswordResetRequest.Fail("This server cannot recover accounts yet."));

    /// <summary>Sets a new password using a single-use reset token.</summary>
    Task<ClientCommandResult> ResetPasswordAsync(
        string username,
        string resetToken,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail("This server cannot reset passwords yet."));

    /// <summary>Changes the password of the signed-in account.</summary>
    Task<ClientCommandResult> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail("This server cannot change passwords yet."));

    /// <summary>Deletes the signed-in account and its data.</summary>
    Task<ClientCommandResult> DeleteAccountAsync(
        string password,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail("This server cannot delete accounts yet."));

    /// <summary>Deletes an account and its data using a single-use reset token.</summary>
    Task<ClientCommandResult> DeleteAccountWithTokenAsync(
        string username,
        string resetToken,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail("This server cannot delete accounts yet."));

    /// <summary>Creates a character.</summary>
    Task<ClientCommandResult> CreateCharacterAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Deletes a character.</summary>
    Task<ClientCommandResult> DeleteCharacterAsync(string characterId, CancellationToken cancellationToken = default);

    /// <summary>Enters the game with a character.</summary>
    Task<ClientCommandResult> SelectCharacterAsync(string characterId, CancellationToken cancellationToken = default);

    /// <summary>Sends a chat line to nearby players.</summary>
    Task<ClientCommandResult> SendChatAsync(string message, CancellationToken cancellationToken = default);

    /// <summary>Sends an administrative command to the server.</summary>
    /// <param name="action">The administrative action.</param>
    /// <param name="target">The player, account, character or address named by the action.</param>
    /// <param name="text">The reason or announcement text.</param>
    /// <param name="map">The destination map for a teleport.</param>
    /// <param name="x">The destination tile X for a teleport.</param>
    /// <param name="y">The destination tile Y for a teleport.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the control frame was sent; the server's authorization check decides the result.</returns>
    Task<ClientCommandResult> SendAdminCommandAsync(
        AdminActionKind action,
        string target = "",
        string text = "",
        Guid map = default,
        int x = 0,
        int y = 0,
        CancellationToken cancellationToken = default);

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
