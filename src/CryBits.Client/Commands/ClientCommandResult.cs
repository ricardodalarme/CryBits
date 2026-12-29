namespace CryBits.Client.Commands;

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
