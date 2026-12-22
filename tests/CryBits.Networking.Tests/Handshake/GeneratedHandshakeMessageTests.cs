using System.Buffers;
using CryBits.Core.Hashing;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using ProtocolError = CryBits.Networking.Messages.ProtocolError;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>
/// Proves the handshake surface is the generated one: every schema message
/// round-trips through its generated codec, including the embedded
/// <c>ProtocolVersion</c> struct and every <c>hash32</c> field.
/// </summary>
public sealed class GeneratedHandshakeMessageTests
{
    private static readonly ContentHash SchemaHash = ContentHash.FromUtf8("generated-schema");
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
            SchemaHash,
            "crybits-client/9.9.9",
            Revision,
            0xDEADBEEFCAFEF00Dul);

        ClientHello decoded = ClientHello.ReadFrom(Encode(clientHello.WriteTo));

        Assert.Equal((ushort)3, decoded.Version.Major);
        Assert.Equal((ushort)11, decoded.Version.Minor);
        Assert.Equal(SchemaHash, decoded.SchemaHash);
        Assert.Equal("crybits-client/9.9.9", decoded.ClientVersion);
        Assert.Equal(Revision, decoded.ContentRevision);
        Assert.Equal(0xDEADBEEFCAFEF00Dul, decoded.Capabilities);
    }

    [Fact]
    public void ProtocolVersion_StandaloneStructRoundTrips()
    {
        var version = new ProtocolVersion(7, 9);

        ProtocolVersion decoded = ProtocolVersion.ReadFrom(Encode(version.WriteTo));

        Assert.Equal(version.Major, decoded.Major);
        Assert.Equal(version.Minor, decoded.Minor);
    }

    [Fact]
    public void ClientHello_Hash32IsThirtyTwoBytes()
    {
        var hello = new ClientHello(new ProtocolVersion(1, 0), SchemaHash, string.Empty, Revision, 0);
        byte[] payload = Encode(hello.WriteTo);

        // 2 + 2 version, 32 hash32, 4 length prefix, 16 uuid, 8 capabilities.
        Assert.Equal(64, payload.Length);
    }

    [Fact]
    public void ServerHello_RoundTrips()
    {
        var hello = new ServerHello(Token, 30, 15, ManifestHash, 123456789ul, 0xFFul);

        ServerHello decoded = ServerHello.ReadFrom(Encode(hello.WriteTo));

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

        Authenticate decoded = Authenticate.ReadFrom(Encode(authenticate.WriteTo));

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

        var result = new AuthResult(Revision, slots, 0);
        AuthResult decoded = AuthResult.ReadFrom(Encode(result.WriteTo));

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
        var result = new AuthResult(Revision, new CharacterSummary[7], 0);
        var writer = new ArrayBufferWriter<byte>();

        Assert.Throws<ProtocolEncodeException>(() => result.WriteTo(writer));
    }

    [Fact]
    public void SelectCharacter_RoundTrips()
    {
        var selection = new SelectCharacter(Token);

        SelectCharacter decoded = SelectCharacter.ReadFrom(Encode(selection.WriteTo));

        Assert.Equal(Token, decoded.CharacterId);
    }

    [Fact]
    public void ContentManifest_RoundTrips()
    {
        var manifest = new ContentManifest(Revision, 4242u, ManifestHash, Revision);

        ContentManifest decoded = ContentManifest.ReadFrom(Encode(manifest.WriteTo));

        Assert.Equal(Revision, decoded.ContentRevision);
        Assert.Equal(4242u, decoded.AssetCount);
        Assert.Equal(ManifestHash, decoded.ManifestHash);
    }

    [Fact]
    public void ZoneReady_RoundTrips()
    {
        var ready = new ZoneReady(Token, Revision);

        ZoneReady decoded = ZoneReady.ReadFrom(Encode(ready.WriteTo));

        Assert.Equal(Token, decoded.ZoneId);
        Assert.Equal(Revision, decoded.ContentRevision);
    }

    [Fact]
    public void ProtocolErrorMessage_RoundTrips()
    {
        var message = new ProtocolError(7, "content mismatch");

        ProtocolError decoded = ProtocolError.ReadFrom(Encode(message.WriteTo));

        Assert.Equal((ushort)7, decoded.Code);
        Assert.Equal("content mismatch", decoded.Detail);
    }

    [Fact]
    public void MessageRegistry_ReadsGeneratedHandshakeMessages()
    {
        var hello = new ClientHello(new ProtocolVersion(1, 2), SchemaHash, "build", Revision, 3);
        byte[] payload = Encode(hello.WriteTo);

        bool found = MessageRegistry.TryRead(
            MessageIds.ClientHello,
            payload,
            out object? message,
            out ProtocolDecodeError error);

        Assert.True(found);
        Assert.False(error.IsError);
        ClientHello decoded = Assert.IsType<ClientHello>(message);
        Assert.Equal(hello.SchemaHash, decoded.SchemaHash);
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
    public void ProtocolSchema_HashIsFrozen()
    {
        // A schema or canonicalizer change is a deliberate protocol break: update
        // this literal in the same commit that changes tests/CryBits.CodeGen
        // golden sources, never to make an accidental drift pass.
        Assert.Equal(
            "e86ce700c93aa60a6375228e7658cf616cd65ce925c9827a11b5556c5c39a228",
            ProtocolSchema.Hash.ToHex());
    }

    [Fact]
    public void ProtocolSchema_HashIsARealSha256Identity()
    {
        Assert.NotEqual(ContentHash.Empty, ProtocolSchema.Hash);
        Assert.Equal(ProtocolSchema.Hash, ContentHash.Parse(ProtocolSchema.Hash.ToHex()));
        Assert.Equal(64, ProtocolSchema.Hash.ToHex().Length);
    }

    [Fact]
    public void HandshakeMessagesFitTheirSchemaPayloadBounds()
    {
        var hello = new ClientHello(new ProtocolVersion(1, 0), SchemaHash, new string('v', 64), Revision, 0);
        byte[] payload = Encode(hello.WriteTo);

        Assert.True(payload.Length <= FrameCodec.MaxControlPayloadLength);
    }

    private static byte[] Encode(Action<IBufferWriter<byte>> write)
    {
        var writer = new ArrayBufferWriter<byte>();
        write(writer);
        return writer.WrittenSpan.ToArray();
    }
}
