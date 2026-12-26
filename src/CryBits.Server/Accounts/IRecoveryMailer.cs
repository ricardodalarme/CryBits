namespace CryBits.Server.Accounts;

/// <summary>
/// The mail seam used to send account recovery messages.
/// </summary>
/// <remarks>
/// The engine ships no SMTP transport. A server owner or host supplies an implementation through
/// dependency injection and reports <see cref="IsConfigured"/> as <see langword="true"/> when mail can
/// actually be delivered. Without a configured mailer, players recover with a recovery code or an admin
/// reset. Implementations must never log the reset token or address.
/// </remarks>
public interface IRecoveryMailer
{
    /// <summary>Returns whether mail can be delivered.</summary>
    bool IsConfigured { get; }

    /// <summary>Sends a password reset message.</summary>
    /// <param name="email">The destination address stored on the account.</param>
    /// <param name="username">The account display name, for the message body.</param>
    /// <param name="resetToken">The single-use reset token to include.</param>
    /// <param name="expiresAt">When the token expires.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>A task that completes when the message was handed to the transport.</returns>
    Task SendPasswordResetAsync(
        string email,
        string username,
        string resetToken,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default);
}

/// <summary>The default mail seam when no mail server is configured.</summary>
public sealed class NoopRecoveryMailer : IRecoveryMailer
{
    /// <inheritdoc />
    public bool IsConfigured => false;

    /// <inheritdoc />
    public Task SendPasswordResetAsync(
        string email,
        string username,
        string resetToken,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No recovery mailer is configured.");
}
