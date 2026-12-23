using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using CryBits.Core.Hashing;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Security;

public sealed class LoginMessageTests
{
    private static readonly ContentHash Contract = ContentHash.FromUtf8("login-contract");
    private static readonly Guid Account = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly Guid Nonce = Guid.Parse("12345678-1234-5678-1234-567812345678");

    private static byte[] Encode(ushort id, object message)
    {
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(id, message, writer));
        return writer.WrittenSpan.ToArray();
    }

    private static T Decode<T>(ushort id, byte[] payload)
        where T : struct
    {
        Assert.True(MessageRegistry.TryRead(id, payload, out object? decoded, out ProtocolDecodeError error), error.Detail);
        return Assert.IsType<T>(decoded);
    }

    [Fact]
    public void LoginHello_has_the_exact_field_order_and_round_trips()
    {
        var hello = new LoginHello(new ProtocolVersion(1, 2), Contract, "cli", LoginPurpose.Recovery);
        byte[] bytes = Encode(MessageIds.LoginHello, hello);

        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(bytes));
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)));
        Assert.Equal(Contract.ToHex(), Convert.ToHexString(bytes, 4, 32).ToLowerInvariant());
        Assert.Equal((ushort)3, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(36)));
        Assert.Equal("cli"u8.ToArray(), bytes[38..41]);
        Assert.Equal((byte)LoginPurpose.Recovery, bytes[41]);
        Assert.Equal(42, bytes.Length);

        LoginHello decoded = Decode<LoginHello>(MessageIds.LoginHello, bytes);
        Assert.Equal(new ProtocolVersion(1, 2), decoded.Version);
        Assert.Equal(Contract, decoded.ContractHash);
        Assert.Equal("cli", decoded.ClientVersion);
        Assert.Equal(LoginPurpose.Recovery, decoded.Purpose);
    }

    [Fact]
    public void LoginResult_success_and_failure_round_trip_and_redact_everything()
    {
        var success = new LoginResult(
            0,
            Account,
            Nonce,
            new byte[147],
            new byte[32],
            new byte[32],
            "game.example.org",
            7777);
        byte[] bytes = Encode(MessageIds.LoginResult, success);
        LoginResult decoded = Decode<LoginResult>(MessageIds.LoginResult, bytes);

        Assert.Equal((ushort)0, decoded.ErrorCode);
        Assert.Equal(Account, decoded.AccountId);
        Assert.Equal(Nonce, decoded.ClientNonce);
        Assert.Equal(147, decoded.ConnectToken.Length);
        Assert.Equal(32, decoded.ClientToServerRootKey.Length);
        Assert.Equal(32, decoded.ServerToClientRootKey.Length);
        Assert.Equal("game.example.org", decoded.GameHost);
        Assert.Equal((ushort)7777, decoded.GamePort);

        Assert.Equal("LoginResult(ErrorCode=0)", success.ToString());
        Assert.DoesNotContain(Account.ToString("D"), success.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("game.example.org", success.ToString(), StringComparison.Ordinal);

        var failure = new LoginResult(
            (ushort)AccountError.InvalidPassword,
            Guid.Empty,
            Nonce,
            ReadOnlyMemory<byte>.Empty,
            ReadOnlyMemory<byte>.Empty,
            ReadOnlyMemory<byte>.Empty,
            string.Empty,
            0);
        LoginResult decodedFailure = Decode<LoginResult>(MessageIds.LoginResult, Encode(MessageIds.LoginResult, failure));
        Assert.Equal((ushort)AccountError.InvalidPassword, decodedFailure.ErrorCode);
        Assert.Equal(Nonce, decodedFailure.ClientNonce);
        Assert.Equal(0, decodedFailure.ConnectToken.Length);
        Assert.Equal("LoginResult(ErrorCode=3)", failure.ToString());
    }

    [Fact]
    public void Account_action_messages_round_trip_and_redact_credentials()
    {
        var authenticate = new AccountActionAuthenticate("hero", "correct-horse", Nonce);
        AccountActionAuthenticate decoded = Decode<AccountActionAuthenticate>(
            MessageIds.AccountActionAuthenticate,
            Encode(MessageIds.AccountActionAuthenticate, authenticate));
        Assert.Equal("hero", decoded.Username);
        Assert.Equal("correct-horse", decoded.Password);
        Assert.Equal(Nonce, decoded.ClientNonce);
        Assert.Equal(nameof(AccountActionAuthenticate), authenticate.ToString());
        Assert.DoesNotContain("correct-horse", authenticate.ToString(), StringComparison.Ordinal);

        var authenticated = new AccountActionAuthenticated(0, Account, Nonce);
        byte[] bytes = Encode(MessageIds.AccountActionAuthenticated, authenticated);
        Assert.Equal(34, bytes.Length);
        AccountActionAuthenticated decodedResult = Decode<AccountActionAuthenticated>(
            MessageIds.AccountActionAuthenticated, bytes);
        Assert.Equal(Account, decodedResult.AccountId);
        Assert.Equal(Nonce, decodedResult.ClientNonce);
        Assert.Equal("AccountActionAuthenticated(ErrorCode=0)", authenticated.ToString());
    }

    [Theory]
    [InlineData(MessageIds.LoginHello)]
    [InlineData(MessageIds.LoginResult)]
    [InlineData(MessageIds.AccountActionAuthenticate)]
    [InlineData(MessageIds.AccountActionAuthenticated)]
    public void Random_bytes_never_throw_for_login_messages(ushort id)
    {
        var random = new Random(77);
        for (var round = 0; round < 500; round++)
        {
            var bytes = new byte[random.Next(0, 600)];
            random.NextBytes(bytes);
            _ = MessageRegistry.TryRead(id, bytes, out _, out _);
        }
    }

    [Fact]
    public void Over_limit_fields_are_refused_on_write_with_ProtocolEncodeException()
    {
        var hello = new LoginHello(new ProtocolVersion(1, 0), Contract, new string('v', 65), LoginPurpose.SignIn);
        Assert.Throws<ProtocolEncodeException>(() => Encode(MessageIds.LoginHello, hello));

        var badPurpose = new LoginHello(new ProtocolVersion(1, 0), Contract, "ok", (LoginPurpose)9);
        Assert.Throws<ProtocolEncodeException>(() => Encode(MessageIds.LoginHello, badPurpose));

        var longToken = new LoginResult(0, Account, Nonce, new byte[161], new byte[32], new byte[32], "host", 1);
        Assert.Throws<ProtocolEncodeException>(() => Encode(MessageIds.LoginResult, longToken));

        var shortRoot = new LoginResult(0, Account, Nonce, new byte[147], new byte[31], new byte[32], "host", 1);
        Assert.Throws<ProtocolEncodeException>(() => Encode(MessageIds.LoginResult, shortRoot));

        var inconsistentSuccess = new LoginResult(0, Account, Nonce, new byte[147], new byte[32], new byte[32], "", 1);
        Assert.Throws<ProtocolEncodeException>(() => Encode(MessageIds.LoginResult, inconsistentSuccess));

        var inconsistentFailure = new LoginResult(3, Account, Nonce, ReadOnlyMemory<byte>.Empty, ReadOnlyMemory<byte>.Empty, ReadOnlyMemory<byte>.Empty, "", 0);
        Assert.Throws<ProtocolEncodeException>(() => Encode(MessageIds.LoginResult, inconsistentFailure));

        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.Authenticate,
            new Authenticate(new string('u', 81), "password-1", Nonce)));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.Authenticate,
            new Authenticate("hero", new string('p', 513), Nonce)));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.AccountActionAuthenticate,
            new AccountActionAuthenticate("hero", new string('p', 513), Nonce)));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.AccountActionAuthenticated,
            new AccountActionAuthenticated(1, Account, Nonce)));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.Register,
            new Register("hero", "password-1", new string('e', 257))));
    }

    [Fact]
    public void Pre_read_bounds_refuse_oversize_declared_fields_before_wire_allocation()
    {
        // Authenticate declares an 81-byte username (over the 80-byte login bound) with enough bytes.
        var payload = new byte[2 + 81 + 2 + 2 + 16];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, 81);
        payload.AsSpan(2, 81).Fill((byte)'a');
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(83), 2);
        payload[85] = (byte)'p';
        payload[86] = (byte)'w';
        Assert.False(MessageRegistry.TryRead(MessageIds.Authenticate, payload, out _, out ProtocolDecodeError error));
        Assert.Equal(ProtocolDecodeErrorCode.MalformedPayload, error.Code);

        // A huge declared string length with a tiny payload is refused without trusting the length.
        var huge = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(huge, 5000);
        Assert.False(MessageRegistry.TryRead(MessageIds.Authenticate, huge, out _, out _));

        // A Register frame over the computed frame size is refused.
        var register = new byte[2 + 80 + 2 + 512 + 2 + 256 + 1];
        BinaryPrimitives.WriteUInt16LittleEndian(register, 80);
        BinaryPrimitives.WriteUInt16LittleEndian(register.AsSpan(82 + 80), 512);
        register[82 + 80 + 2 + 512] = 1;
        Assert.False(MessageRegistry.TryRead(MessageIds.Register, register, out _, out _));

        // LoginResult with a total over 560 bytes is refused before reading.
        Assert.False(MessageRegistry.TryRead(MessageIds.LoginResult, new byte[561], out _, out _));
    }

    [Fact]
    public void Recovery_messages_boundaries_and_redaction_still_hold()
    {
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.Register,
            new Register(new string('u', 81), "password-1")));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.RequestPasswordReset,
            new RequestPasswordReset("hero", new string('r', 65))));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.PasswordResetRequested,
            new PasswordResetRequested(0, new string('t', 129), "ok")));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.ResetPassword,
            new ResetPassword("hero", "token", new string('p', 513))));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.ChangePassword,
            new ChangePassword(new string('p', 513), "new-password")));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.DeleteAccount,
            new DeleteAccount(new string('p', 513))));
        Assert.Throws<ProtocolEncodeException>(() => Encode(
            MessageIds.DeleteAccountWithToken,
            new DeleteAccountWithToken("hero", new string('t', 129))));
    }

    [Fact]
    public void Account_error_codes_keep_their_existing_numeric_values()
    {
        Assert.Equal((ushort)1, (ushort)AccountError.InvalidName);
        Assert.Equal((ushort)3, (ushort)AccountError.InvalidPassword);
        Assert.Equal((ushort)25, (ushort)AccountError.InvalidEmail);
    }
}
