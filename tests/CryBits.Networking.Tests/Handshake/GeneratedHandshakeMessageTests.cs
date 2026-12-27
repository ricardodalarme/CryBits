using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using System.Buffers;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>
/// Proves the handshake surface is the generated one: every schema message
/// round-trips through its generated codec, including the embedded
/// <c>ProtocolVersion</c> struct and every <c>hash32</c> field.
/// </summary>
public sealed class GeneratedHandshakeMessageTests
{
    private static readonly ContentHash ContractHash = ContentHash.FromUtf8("generated-schema");
    private static readonly ContentHash ManifestHash = ContentHash.FromUtf8("generated-manifest");
    private static readonly Guid Token = new("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly Guid Revision = new("ffeeddcc-bbaa-9988-7766-554433221100");

    [Fact]
    public void MessageIds_AreStable()
    {
        Assert.Equal(1, MessageIds.ClientHello);
        Assert.Equal(2, MessageIds.ServerHello);
        Assert.Equal(3, MessageIds.Authenticate);
        Assert.Equal(4, MessageIds.AuthResult);
        Assert.Equal(5, MessageIds.SelectCharacter);
        Assert.Equal(6, MessageIds.ContentManifest);
        Assert.Equal(7, MessageIds.ZoneReady);
        Assert.Equal(8, MessageIds.ProtocolError);
    }

    [Fact]
    public void ChannelTable_MatchesTheSchema()
    {
        ushort[] handshakeIds =
        [
            MessageIds.ClientHello,
            MessageIds.ServerHello,
            MessageIds.Authenticate,
            MessageIds.AuthResult,
            MessageIds.SelectCharacter,
            MessageIds.ContentManifest,
            MessageIds.ZoneReady,
            MessageIds.ProtocolError,
        ];

        foreach (ushort id in handshakeIds)
        {
            Assert.Equal(MessageChannel.Control, MessageChannels.Of(id));
            Assert.True(MessageChannels.TryGet(id, out MessageChannel channel));
            Assert.Equal(MessageChannel.Control, channel);
        }

        Assert.Null(MessageChannels.Of(0));
        Assert.Null(MessageChannels.Of(60000));
        Assert.False(MessageChannels.TryGet(60000, out _));
    }

    [Fact]
    public void ProtocolVersion_RoundTripsThroughTheEmbeddedStruct()
    {
        var clientHello = new ClientHello(
            new ProtocolVersion(3, 11),
            ContractHash,
            "crybits-client/9.9.9",
            Revision,
            0xDEADBEEFCAFEF00Dul);

        ClientHello decoded = ClientHello.ReadFrom(Encode(writer => clientHello.WriteTo(writer)));

        Assert.Equal((ushort)3, decoded.Version.Major);
        Assert.Equal((ushort)11, decoded.Version.Minor);
        Assert.Equal(ContractHash, decoded.ContractHash);
        Assert.Equal("crybits-client/9.9.9", decoded.ClientVersion);
        Assert.Equal(Revision, decoded.ContentRevision);
        Assert.Equal(0xDEADBEEFCAFEF00Dul, decoded.Capabilities);
    }

    [Fact]
    public void ClientHello_Hash32IsThirtyTwoBytes()
    {
        var hello = new ClientHello(new ProtocolVersion(1, 0), ContractHash, string.Empty, Revision, 0);
        byte[] payload = Encode(writer => hello.WriteTo(writer));

        // 2 + 2 version, 32 hash32, 4 length prefix, 16 uuid, 8 capabilities.
        Assert.Equal(64, payload.Length);
    }

    [Fact]
    public void ServerHello_RoundTrips()
    {
        var hello = new ServerHello(Token, 30, 15, ManifestHash, 123456789ul, 0xFFul);

        ServerHello decoded = ServerHello.ReadFrom(Encode(writer => hello.WriteTo(writer)));

        Assert.Equal(Token, decoded.SessionToken);
        Assert.Equal((ushort)30, decoded.TickRate);
        Assert.Equal((ushort)15, decoded.SnapshotRate);
        Assert.Equal(ManifestHash, decoded.ContentManifestHash);
        Assert.Equal(123456789ul, decoded.ServerTick);
        Assert.Equal(0xFFul, decoded.Capabilities);
    }

    [Fact]
    public void Authenticate_RoundTrips()
    {
        var authenticate = new Authenticate("player", "secret", Token);

        Authenticate decoded = Authenticate.ReadFrom(Encode(writer => authenticate.WriteTo(writer)));

        Assert.Equal("player", decoded.Username);
        Assert.Equal("secret", decoded.Password);
        Assert.Equal(Token, decoded.ClientNonce);
    }

    [Fact]
    public void AuthResult_RoundTripsEveryCharacterSlot()
    {
        var slots = new CharacterSummary[8];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = i == 0
                ? new CharacterSummary(Token, "first", Revision, 1)
                : i == 7
                    ? new CharacterSummary(Revision, "last", Token, 99)
                    : new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        var result = new AuthResult(Revision, [.. slots], 0);
        AuthResult decoded = AuthResult.ReadFrom(Encode(writer => result.WriteTo(writer)));

        Assert.Equal(Revision, decoded.AccountId);
        Assert.Equal(8, decoded.Characters.Length);
        Assert.Equal((ushort)0, decoded.ErrorCode);
        Assert.Equal(Token, decoded.Characters[0].CharacterId);
        Assert.Equal("first", decoded.Characters[0].Name);
        Assert.Equal((ushort)1, decoded.Characters[0].Level);
        Assert.Equal("last", decoded.Characters[7].Name);
        Assert.Equal((ushort)99, decoded.Characters[7].Level);
        Assert.Equal(string.Empty, decoded.Characters[1].Name);
    }

    [Fact]
    public void AuthResult_RejectsWrongSlotCount()
    {
        var result = new AuthResult(Revision, [.. new CharacterSummary[9]], 0);
        var writer = new ArrayBufferWriter<byte>();

        Assert.Throws<ProtocolEncodeException>(() => result.WriteTo(writer));
    }

    [Fact]
    public void SelectCharacter_RoundTrips()
    {
        var selection = new SelectCharacter(Token);

        SelectCharacter decoded = SelectCharacter.ReadFrom(Encode(writer => selection.WriteTo(writer)));

        Assert.Equal(Token, decoded.CharacterId);
    }

    [Fact]
    public void ContentManifest_RoundTrips()
    {
        var manifest = new ContentManifest(Revision, 4242u, ManifestHash, Revision);

        ContentManifest decoded = ContentManifest.ReadFrom(Encode(writer => manifest.WriteTo(writer)));

        Assert.Equal(Revision, decoded.ContentRevision);
        Assert.Equal(4242u, decoded.AssetCount);
        Assert.Equal(ManifestHash, decoded.ManifestHash);
    }

    [Fact]
    public void ZoneReady_RoundTrips()
    {
        var ready = new ZoneReady(Token, Revision);

        ZoneReady decoded = ZoneReady.ReadFrom(Encode(writer => ready.WriteTo(writer)));

        Assert.Equal(Token, decoded.ZoneId);
        Assert.Equal(Revision, decoded.ContentRevision);
    }

    [Fact]
    public void ProtocolErrorMessage_RoundTrips()
    {
        var message = new ProtocolError(7, "content mismatch");

        ProtocolError decoded = ProtocolError.ReadFrom(Encode(writer => message.WriteTo(writer)));

        Assert.Equal((ushort)7, decoded.Code);
        Assert.Equal("content mismatch", decoded.Detail);
    }

    [Fact]
    public void MessageRegistry_ReadsGeneratedHandshakeMessages()
    {
        var hello = new ClientHello(new ProtocolVersion(1, 2), ContractHash, "build", Revision, 3);
        byte[] payload = Encode(writer => hello.WriteTo(writer));

        bool found = MessageRegistry.TryRead(
            MessageIds.ClientHello,
            payload,
            out object? message,
            out ProtocolDecodeError error);

        Assert.True(found);
        Assert.False(error.IsError);
        ClientHello decoded = Assert.IsType<ClientHello>(message);
        Assert.Equal(hello.ContractHash, decoded.ContractHash);
        Assert.Equal(hello.ClientVersion, decoded.ClientVersion);
    }

    [Fact]
    public void MessageRegistry_ReportsMalformedAndUnknownPayloads()
    {
        bool malformedFound = MessageRegistry.TryRead(
            MessageIds.ClientHello,
            [1, 2],
            out object? malformedMessage,
            out ProtocolDecodeError malformed);

        Assert.False(malformedFound);
        Assert.Null(malformedMessage);
        Assert.Equal(ProtocolDecodeErrorCode.MalformedPayload, malformed.Code);
        Assert.NotNull(malformed.Detail);

        bool unknownFound = MessageRegistry.TryRead(
            40000,
            ReadOnlySpan<byte>.Empty,
            out object? unknown,
            out ProtocolDecodeError missing);

        Assert.False(unknownFound);
        Assert.Equal(ProtocolDecodeErrorCode.UnknownMessageId, missing.Code);
        Assert.Null(unknown);
    }

    [Fact]
    public void Register_and_RegisterResult_RoundTrip_AndRedactSecrets()
    {
        var register = new Register("hero", "password-1");
        Register decodedRegister = Register.ReadFrom(Encode(writer => register.WriteTo(writer)));
        Assert.Equal("hero", decodedRegister.Username);
        Assert.Equal("password-1", decodedRegister.Password);
        Assert.Equal(nameof(Register), register.ToString());

        var result = new RegisterResult(0, "ABCD-EFGH-JKMN-PQRS");
        RegisterResult decodedResult = RegisterResult.ReadFrom(Encode(writer => result.WriteTo(writer)));
        Assert.Equal((ushort)0, decodedResult.ErrorCode);
        Assert.Equal("ABCD-EFGH-JKMN-PQRS", decodedResult.RecoveryCode);
        Assert.DoesNotContain("ABCD-EFGH-JKMN-PQRS", result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ProtocolSchema_HashIsFrozen()
    {
        // A message, channel or component change is a deliberate protocol break: update this literal in the
        // same commit, never to make an accidental drift pass.
        Assert.Equal(
            "71c54bbc065e77dfc38ff9fc4526bdea3a6334848d3a8e38ff89e3054569d0f0",
            NetworkContract.HashFor(RpgShared.Model).ToHex());
    }

    [Fact]
    public void Recovery_messages_RoundTrip_AndRedactSecrets()
    {
        var request = new RequestPasswordReset("hero", "ABCD-EFGH-JKMN-PQRS");
        RequestPasswordReset decodedRequest =
            RequestPasswordReset.ReadFrom(Encode(writer => request.WriteTo(writer)));
        Assert.Equal("hero", decodedRequest.Username);
        Assert.Equal("ABCD-EFGH-JKMN-PQRS", decodedRequest.RecoveryCode);
        Assert.DoesNotContain("ABCD-EFGH-JKMN-PQRS", request.ToString(), StringComparison.Ordinal);

        var requested = new PasswordResetRequested(0, "reset-token", "ABCD-EFGH-JKMN-PQRS");
        PasswordResetRequested decodedRequested =
            PasswordResetRequested.ReadFrom(Encode(writer => requested.WriteTo(writer)));
        Assert.Equal("reset-token", decodedRequested.ResetToken);
        Assert.Equal("ABCD-EFGH-JKMN-PQRS", decodedRequested.NewRecoveryCode);
        Assert.DoesNotContain("reset-token", requested.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ABCD-EFGH-JKMN-PQRS", requested.ToString(), StringComparison.Ordinal);

        var reset = new ResetPassword("hero", "reset-token", "new-password");
        ResetPassword decodedReset = ResetPassword.ReadFrom(Encode(writer => reset.WriteTo(writer)));
        Assert.Equal("reset-token", decodedReset.ResetToken);
        Assert.Equal("new-password", decodedReset.NewPassword);
        Assert.Equal(nameof(ResetPassword), reset.ToString());

        var change = new ChangePassword("old-password", "new-password");
        ChangePassword decodedChange = ChangePassword.ReadFrom(Encode(writer => change.WriteTo(writer)));
        Assert.Equal("old-password", decodedChange.CurrentPassword);
        Assert.Equal("new-password", decodedChange.NewPassword);
        Assert.Equal(nameof(ChangePassword), change.ToString());

        var delete = new DeleteAccount("old-password");
        DeleteAccount decodedDelete = DeleteAccount.ReadFrom(Encode(writer => delete.WriteTo(writer)));
        Assert.Equal("old-password", decodedDelete.Password);
        Assert.Equal(nameof(DeleteAccount), delete.ToString());

        var deleteToken = new DeleteAccountWithToken("hero", "reset-token");
        DeleteAccountWithToken decodedDeleteToken =
            DeleteAccountWithToken.ReadFrom(Encode(writer => deleteToken.WriteTo(writer)));
        Assert.Equal("hero", decodedDeleteToken.Username);
        Assert.Equal("reset-token", decodedDeleteToken.ResetToken);
        Assert.Equal(nameof(DeleteAccountWithToken), deleteToken.ToString());

        var action = new AccountActionResult(0);
        AccountActionResult decodedAction = AccountActionResult.ReadFrom(Encode(writer => action.WriteTo(writer)));
        Assert.Equal((ushort)0, decodedAction.ErrorCode);
        Assert.Contains("ErrorCode=0", action.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ProtocolSchema_HashIsARealSha256Identity()
    {
        Assert.NotEqual(ContentHash.Empty, NetworkContract.HashFor(RpgShared.Model));
        Assert.Equal(NetworkContract.HashFor(RpgShared.Model), ContentHash.Parse(NetworkContract.HashFor(RpgShared.Model).ToHex()));
        Assert.Equal(64, NetworkContract.HashFor(RpgShared.Model).ToHex().Length);
    }

    [Fact]
    public void HandshakeMessagesFitTheirSchemaPayloadBounds()
    {
        var hello = new ClientHello(new ProtocolVersion(1, 0), ContractHash, new string('v', 64), Revision, 0);
        byte[] payload = Encode(writer => hello.WriteTo(writer));

        Assert.True(payload.Length <= FrameCodec.MaxControlPayloadLength);
    }

    private static byte[] Encode(Action<IBufferWriter<byte>> write)
    {
        var writer = new ArrayBufferWriter<byte>();
        write(writer);
        return writer.WrittenSpan.ToArray();
    }
}
