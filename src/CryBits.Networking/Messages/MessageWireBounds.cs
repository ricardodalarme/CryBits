using System.Buffers.Binary;

namespace CryBits.Networking.Messages;

/// <summary>
/// Pre-read bounds for login and account messages.
/// </summary>
/// <remarks>
/// The generic wire reader allocates strings up to 4 KiB and blocks up to 1 MiB before a message's own
/// limits run. These messages carry passwords, recovery codes and tokens, so their declared field
/// lengths and total frame are checked here before the generated reader allocates anything.
/// </remarks>
internal static class MessageWireBounds
{
    public static bool Validate(ushort messageId, ReadOnlySpan<byte> payload)
    {
        switch (messageId)
        {
            case MessageIds.LoginHello:
                return ValidateLoginHello(payload);
            case MessageIds.LoginResult:
                return ValidateLoginResult(payload);
            case MessageIds.Authenticate:
            case MessageIds.AccountActionAuthenticate:
                return ValidateCredentials(payload);
            case MessageIds.AccountActionAuthenticated:
                return payload.Length == 34;
            case MessageIds.Register:
                return ValidateRegister(payload);
            case MessageIds.RegisterResult:
                return ValidateRegisterResult(payload);
            case MessageIds.RequestPasswordReset:
                return ValidateRequestPasswordReset(payload);
            case MessageIds.PasswordResetRequested:
                return ValidatePasswordResetRequested(payload);
            case MessageIds.ResetPassword:
                return ValidateResetPassword(payload);
            case MessageIds.ChangePassword:
                return ValidateChangePassword(payload);
            case MessageIds.DeleteAccount:
                return ValidateDeleteAccount(payload);
            case MessageIds.DeleteAccountWithToken:
                return ValidateDeleteAccountWithToken(payload);
            case MessageIds.AccountActionResult:
                return payload.Length == 2;
            default:
                return true;
        }
    }

    private static bool ValidateLoginHello(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MessageLimits.LoginHelloBytes)
        {
            return false;
        }

        var offset = 0;
        if (!Skip(payload, ref offset, 2 + 2 + 32)
            || !ReadString(payload, ref offset, MessageLimits.LoginClientVersionBytes)
            || !Skip(payload, ref offset, 1))
        {
            return false;
        }

        return offset == payload.Length;
    }

    private static bool ValidateLoginResult(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MessageLimits.LoginResultBytes)
        {
            return false;
        }

        var offset = 0;
        if (!Skip(payload, ref offset, 2 + 16 + 16)
            || !ReadBytes(payload, ref offset, MessageLimits.ConnectTokenMaximumBytes)
            || !ReadBytes(payload, ref offset, 32)
            || !ReadBytes(payload, ref offset, 32)
            || !ReadString(payload, ref offset, MessageLimits.GameHostBytes)
            || !Skip(payload, ref offset, 2))
        {
            return false;
        }

        return offset == payload.Length;
    }

    private static bool ValidateCredentials(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > 2 + MessageLimits.LoginUsernameBytes + 2 + MessageLimits.LoginPasswordBytes + 16)
        {
            return false;
        }

        var offset = 0;
        if (!ReadString(payload, ref offset, MessageLimits.LoginUsernameBytes)
            || !ReadString(payload, ref offset, MessageLimits.LoginPasswordBytes)
            || !Skip(payload, ref offset, 16))
        {
            return false;
        }

        return offset == payload.Length;
    }

    private static bool ValidateRegister(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > 2 + MessageLimits.LoginUsernameBytes + 2 + MessageLimits.LoginPasswordBytes
            + 2 + MessageLimits.EmailBytes)
        {
            return false;
        }

        var offset = 0;
        if (!ReadString(payload, ref offset, MessageLimits.LoginUsernameBytes)
            || !ReadString(payload, ref offset, MessageLimits.LoginPasswordBytes)
            || !ReadString(payload, ref offset, MessageLimits.EmailBytes))
        {
            return false;
        }

        return offset == payload.Length;
    }

    private static bool ValidateRegisterResult(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        return Skip(payload, ref offset, 2)
            && ReadString(payload, ref offset, MessageLimits.RecoveryCodeBytes)
            && offset == payload.Length;
    }

    private static bool ValidateRequestPasswordReset(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        return ReadString(payload, ref offset, MessageLimits.LoginUsernameBytes)
            && ReadString(payload, ref offset, MessageLimits.RecoveryCodeBytes)
            && offset == payload.Length;
    }

    private static bool ValidatePasswordResetRequested(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        return Skip(payload, ref offset, 2)
            && ReadString(payload, ref offset, MessageLimits.ResetTokenBytes)
            && ReadString(payload, ref offset, MessageLimits.RecoveryCodeBytes)
            && offset == payload.Length;
    }

    private static bool ValidateResetPassword(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        return ReadString(payload, ref offset, MessageLimits.LoginUsernameBytes)
            && ReadString(payload, ref offset, MessageLimits.ResetTokenBytes)
            && ReadString(payload, ref offset, MessageLimits.LoginPasswordBytes)
            && offset == payload.Length;
    }

    private static bool ValidateChangePassword(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        return ReadString(payload, ref offset, MessageLimits.LoginPasswordBytes)
            && ReadString(payload, ref offset, MessageLimits.LoginPasswordBytes)
            && offset == payload.Length;
    }

    private static bool ValidateDeleteAccount(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        return ReadString(payload, ref offset, MessageLimits.LoginPasswordBytes)
            && offset == payload.Length;
    }

    private static bool ValidateDeleteAccountWithToken(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        return ReadString(payload, ref offset, MessageLimits.LoginUsernameBytes)
            && ReadString(payload, ref offset, MessageLimits.ResetTokenBytes)
            && offset == payload.Length;
    }

    private static bool Skip(ReadOnlySpan<byte> payload, ref int offset, int count)
    {
        if (count < 0 || payload.Length - offset < count)
        {
            return false;
        }

        offset += count;
        return true;
    }

    private static bool ReadString(ReadOnlySpan<byte> payload, ref int offset, int maxBytes)
    {
        if (payload.Length - offset < 2)
        {
            return false;
        }

        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(payload[offset..]);
        offset += 2;
        return length <= maxBytes && Skip(payload, ref offset, length);
    }

    private static bool ReadBytes(ReadOnlySpan<byte> payload, ref int offset, int maxBytes)
    {
        if (payload.Length - offset < 4)
        {
            return false;
        }

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(payload[offset..]);
        offset += 4;
        return length <= maxBytes && Skip(payload, ref offset, (int)length);
    }
}
