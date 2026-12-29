using CryBits.Client.Commands;

namespace CryBits.Client.Login;

/// <summary>The account requests the login flow makes, so the flow can be tested without a server.</summary>
public interface IAccountActions
{
    /// <summary>Connects and authenticates.</summary>
    Task<ClientCommandResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default
    );

    /// <summary>Creates an account. It does not sign in.</summary>
    Task<ClientCommandResult> RegisterAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default
    );

    /// <summary>Requests a password reset token.</summary>
    Task<ClientPasswordResetRequest> RequestPasswordResetAsync(
        string username,
        string recoveryCode,
        CancellationToken cancellationToken = default
    );

    /// <summary>Sets a new password with a reset token.</summary>
    Task<ClientCommandResult> ResetPasswordAsync(
        string username,
        string resetToken,
        string newPassword,
        CancellationToken cancellationToken = default
    );

    /// <summary>Changes the password of the signed-in account and signs out.</summary>
    Task<ClientCommandResult> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default
    );

    /// <summary>Deletes the signed-in account and its data and signs out.</summary>
    Task<ClientCommandResult> DeleteAccountAsync(string password, CancellationToken cancellationToken = default);
}
