using System.Collections.Immutable;
using System.Text;

namespace CryBits.Networking.Messages;

/// <summary>A message with limits below what the wire itself allows. Checked both ways.</summary>
internal interface IBoundedMessage
{
    /// <summary>What is over its limit, or null.</summary>
    string? Violation();
}

internal static class MessageLimits
{
    /// <summary>The character slots of an account.</summary>
    private const int CharacterSlots = 8;

    /// <summary>The longest client version string in <c>LoginHello</c>.</summary>
    public const int LoginClientVersionBytes = 64;

    /// <summary>The longest account name in a login or recovery message.</summary>
    public const int LoginUsernameBytes = 80;

    /// <summary>The longest password in a login or account message.</summary>
    public const int LoginPasswordBytes = 512;

    /// <summary>The longest recovery code in a login or recovery message.</summary>
    public const int RecoveryCodeBytes = 64;

    /// <summary>The longest reset token in a login or recovery message.</summary>
    public const int ResetTokenBytes = 128;

    /// <summary>The longest email address in <c>Register</c>.</summary>
    public const int EmailBytes = 256;

    /// <summary>The longest game host in <c>LoginResult</c>.</summary>
    public const int GameHostBytes = 253;

    /// <summary>The largest encoded <c>LoginResult</c> frame.</summary>
    public const int LoginResultBytes = 560;

    /// <summary>The largest encoded <c>LoginHello</c> frame.</summary>
    public const int LoginHelloBytes = 103;

    /// <summary>The largest accepted connect token size in bytes before semantic validation.</summary>
    public const int ConnectTokenMaximumBytes = 160;

    /// <summary>The most equipment slots a listed character has.</summary>
    public const int EquipmentSlots = 16;

    public static string? Text(string? value, int maximumBytes) =>
        Encoding.UTF8.GetByteCount(value ?? "") > maximumBytes ? $"A text is over {maximumBytes} bytes." : null;

    public static string? Characters(ImmutableArray<CharacterSummary> value)
    {
        if (value.IsDefault)
        {
            return null;
        }

        if (value.Length > CharacterSlots)
        {
            return $"More than {CharacterSlots} characters.";
        }

        foreach (var character in value)
        {
            if (!character.Equipment.IsDefault && character.Equipment.Length > EquipmentSlots)
            {
                return $"More than {EquipmentSlots} equipment slots.";
            }
        }

        return null;
    }

    public static string? LoginResultViolation(LoginResult value)
    {
        if (value.ClientToServerRootKey.Length != 0 && value.ClientToServerRootKey.Length != 32)
        {
            return "A client-to-server root key is 0 or 32 bytes.";
        }

        if (value.ServerToClientRootKey.Length != 0 && value.ServerToClientRootKey.Length != 32)
        {
            return "A server-to-client root key is 0 or 32 bytes.";
        }

        if (value.ConnectToken.Length > ConnectTokenMaximumBytes)
        {
            return $"A connect token is over {ConnectTokenMaximumBytes} bytes.";
        }

        if (Text(value.GameHost, GameHostBytes) is { } hostViolation)
        {
            return hostViolation;
        }

        if (value.ErrorCode != 0)
        {
            if (value.AccountId != Guid.Empty
                || value.ConnectToken.Length != 0
                || value.ClientToServerRootKey.Length != 0
                || value.ServerToClientRootKey.Length != 0
                || value.GameHost.Length != 0
                || value.GamePort != 0)
            {
                return "A failed login result carries no account, token, root key or game endpoint.";
            }

            return null;
        }

        if (value.AccountId == Guid.Empty
            || value.ConnectToken.Length is not (147 or 151)
            || value.ClientToServerRootKey.Length != 32
            || value.ServerToClientRootKey.Length != 32
            || string.IsNullOrEmpty(value.GameHost)
            || value.GamePort == 0)
        {
            return "A successful login result carries an account, token, both root keys and a game endpoint.";
        }

        return null;
    }
}
