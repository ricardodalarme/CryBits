using System.Collections.Immutable;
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

/// <summary>The outcome of requesting a password reset.</summary>
/// <param name="Succeeded">Whether the request was accepted.</param>
/// <param name="Error">The player-safe failure, or <see langword="null"/>.</param>
/// <param name="ResetToken">The single-use reset token, or <see langword="null"/> when refused.</param>
/// <param name="NewRecoveryCode">The rotated recovery code, or <see langword="null"/> when refused.</param>
public sealed record ClientPasswordResetRequest(
    bool Succeeded,
    string? Error,
    string? ResetToken,
    string? NewRecoveryCode
)
{
    /// <summary>Creates a successful result.</summary>
    /// <param name="resetToken">The reset token.</param>
    /// <param name="newRecoveryCode">The rotated recovery code.</param>
    /// <returns>The result.</returns>
    public static ClientPasswordResetRequest Ok(string resetToken, string newRecoveryCode) =>
        new(true, null, resetToken, newRecoveryCode);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The player-safe message.</param>
    /// <returns>The result.</returns>
    public static ClientPasswordResetRequest Fail(string error) => new(false, error, null, null);

#pragma warning disable IDE0051 // The compiler calls PrintMembers from ToString; it redacts the reset token and recovery code.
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
#pragma warning restore IDE0051
}

/// <summary>One character of the account.</summary>
/// <param name="Id">The stable character identity.</param>
/// <param name="Name">The display name.</param>
/// <param name="Level">The level.</param>
/// <param name="ClassId">The class definition identity.</param>
/// <param name="LookId">The chosen look, or empty for the class sprite.</param>
/// <param name="Equipment">The worn items that change the look, indexed by equipment slot.</param>
public sealed record AccountCharacter(
    string Id,
    string Name,
    int Level,
    string ClassId,
    Guid LookId = default,
    ImmutableArray<Guid> Equipment = default
);

/// <summary>The characters of the account, or why they could not be listed.</summary>
/// <param name="Characters">The characters.</param>
/// <param name="Error">The player-safe failure, or <see langword="null"/>.</param>
public sealed record CharacterListResult(IReadOnlyList<AccountCharacter> Characters, string? Error)
{
    /// <summary>Returns whether the list was read.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Creates a successful result.</summary>
    /// <param name="characters">The characters.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Ok(IReadOnlyList<AccountCharacter> characters) => new(characters, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The player-safe message.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Fail(string error) => new([], error);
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
