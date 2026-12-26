using CryBits.Networking.Messages;

namespace CryBits.Client.Session;

// What the player is told when the server refuses an account or character request.
internal static class AccountErrorText
{
    public static string Describe(AccountError error) => error switch
    {
        AccountError.InvalidName => "That name is not allowed. Use 3 or more letters and digits.",
        AccountError.NameTooShort => "That name is too short. Use 3 or more characters.",
        AccountError.NameTooLong => "That name is too long. Use at most 20 characters.",
        AccountError.NameHasInvalidCharacters => "That name can use only letters, digits and underscores.",
        AccountError.NameReserved => "That name is reserved.",
        AccountError.NameLooksLikeAnother => "That name uses characters that look like another name or a reserved word.",
        AccountError.NameTaken => "That name is already taken.",
        AccountError.InvalidPassword => "The password must have 8 to 128 characters.",
        AccountError.RegistrationClosed => "This server does not accept new accounts.",
        AccountError.TooManyAttempts => "Too many attempts. Wait a minute and try again.",
        AccountError.TooManyCharacters => "This account has no free character slot.",
        AccountError.UnknownClass => "The game has no such class.",
        AccountError.UnknownLook => "The game does not offer that look for this class.",
        AccountError.CharacterNotFound => "That character no longer exists.",
        AccountError.CharacterInUse => "That character is playing right now.",
        AccountError.InvalidRecoveryCode => "That recovery code is not valid.",
        AccountError.InvalidResetToken => "That reset code is not valid or was already used.",
        AccountError.ResetTokenExpired => "That reset code has expired. Request a new one.",
        AccountError.InvalidCurrentPassword => "That password is not correct.",
        AccountError.EmailRecoveryUnavailable => "Email recovery is not available on this server.",
        AccountError.AccountNotFound => "That account does not exist.",
        AccountError.InvalidEmail => "That email address is not valid.",
        AccountError.InvalidCredentials => "The username or password is incorrect.",
        _ => "The server could not complete the request.",
    };
}
