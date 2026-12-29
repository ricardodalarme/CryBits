namespace CryBits.Client.Login;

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
