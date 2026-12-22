using CryBits.Core.Hashing;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>Builders and state-drivers shared by the handshake tests.</summary>
internal static class HandshakeTestData
{
    internal static readonly ProtocolVersion Version = new(1, 0);
    internal static readonly ContentHash ContractHash = ContentHash.FromUtf8("w5-c handshake schema");
    internal static readonly ContentHash ManifestHash = ContentHash.FromUtf8("w5-c handshake manifest");
    internal static readonly Guid SessionToken = new("11111111-2222-3333-4444-555555555555");
    internal static readonly Guid ContentRevision = new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    internal static readonly Guid AccountId = new("00112233-4455-6677-8899-aabbccddeeff");
    internal static readonly Guid CharacterId = new("12345678-1234-5678-1234-567812345678");
    internal static readonly Guid OtherCharacterId = new("87654321-4321-8765-4321-876543218765");
    internal static readonly Guid ZoneId = new("0f0f0f0f-1e1e-2d2d-3c3c-4b4b4b4b4b4b");
    internal const string ClientVersion = "crybits-client/0.1.0-test";

    internal static CharacterSummary[] Characters(params Guid[] characterIds)
    {
        var slots = new CharacterSummary[8];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = i < characterIds.Length && characterIds[i] != Guid.Empty
                ? new CharacterSummary(characterIds[i], "hero" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), CharacterId, 1)
                : new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        return slots;
    }

    internal static ClientHandshake NewClient(
        ulong requiredCapabilities = 0,
        long deadline = long.MaxValue,
        Guid? contentRevision = null,
        ulong capabilities = 0)
    {
        return new ClientHandshake(new ClientHandshakeOptions(
            Version,
            ContractHash,
            ClientVersion,
            contentRevision ?? ContentRevision,
            capabilities,
            requiredCapabilities,
            deadline));
    }

    internal static ServerHandshakeOptions ServerOptions(
        ulong requiredCapabilities = 0,
        long deadline = long.MaxValue,
        ulong capabilities = 0)
    {
        return new ServerHandshakeOptions(
            Version,
            ContractHash,
            SessionToken,
            30,
            10,
            ContentRevision,
            ManifestHash,
            512,
            9000,
            capabilities,
            requiredCapabilities,
            deadline);
    }

    internal static ServerHandshake NewServer(
        ulong requiredCapabilities = 0,
        long deadline = long.MaxValue,
        ulong capabilities = 0)
    {
        return new ServerHandshake(ServerOptions(requiredCapabilities, deadline, capabilities));
    }

    internal static ClientHello Hello(
        ProtocolVersion? version = null,
        ContentHash? schemaHash = null,
        ulong capabilities = 0,
        Guid? contentRevision = null)
    {
        return new ClientHello(
            version ?? Version,
            schemaHash ?? ContractHash,
            ClientVersion,
            contentRevision ?? ContentRevision,
            capabilities);
    }

    internal static ServerHello ServerHello(ulong capabilities = 0)
    {
        return new ServerHello(SessionToken, 30, 10, ManifestHash, 9000, capabilities);
    }

    internal static Authenticate Credentials(string password = "correct-horse-battery-staple")
    {
        return new Authenticate("player-one", password, new Guid("99999999-8888-7777-6666-555555555555"));
    }

    internal static AuthResult AuthSuccess(Guid? characterId = null)
    {
        return new AuthResult(AccountId, [.. Characters(characterId ?? CharacterId)], 0);
    }

    internal static AuthResult AuthFailure(ushort errorCode)
    {
        return new AuthResult(Guid.Empty, [.. Characters()], errorCode);
    }

    internal static SelectCharacter Selection(Guid? characterId = null)
    {
        return new SelectCharacter(characterId ?? CharacterId);
    }

    internal static ZoneReady ZoneReady(Guid? contentRevision = null)
    {
        return new ZoneReady(ZoneId, contentRevision ?? ContentRevision);
    }

    /// <summary>Drives a client machine to a state through legal transitions only.</summary>
    internal static ClientHandshake NewClientAt(ClientHandshakeState target)
    {
        var client = NewClient();
        if (target == ClientHandshakeState.Connecting)
        {
            return client;
        }

        Assert.Equal(HandshakeAction.SendClientHello, client.Begin().Action);
        if (target == ClientHandshakeState.AwaitingServerHello)
        {
            return client;
        }

        Assert.Equal(HandshakeAction.None, client.AcceptServerHello(ServerHello(), 0, 100).Action);
        if (target == ClientHandshakeState.Authenticating)
        {
            return client;
        }

        Assert.Equal(HandshakeAction.SendAuthenticate, client.SubmitAuthenticate(Credentials(), 0, 100).Action);
        if (target == ClientHandshakeState.AwaitingAuthResult)
        {
            return client;
        }

        Assert.Equal(HandshakeAction.None, client.AcceptAuthResult(AuthSuccess(), 0, 100).Action);
        if (target == ClientHandshakeState.SelectingCharacter)
        {
            return client;
        }

        Assert.Equal(HandshakeAction.SendSelectCharacter, client.SubmitSelectCharacter(Selection(), 0, 100).Action);
        if (target == ClientHandshakeState.AwaitingContentManifest)
        {
            return client;
        }

        var manifest = new ContentManifest(ContentRevision, 512, ManifestHash, Guid.Empty);
        Assert.Equal(HandshakeAction.None, client.AcceptContentManifest(manifest, 0, 100).Action);
        if (target == ClientHandshakeState.LoadingContent)
        {
            return client;
        }

        Assert.Equal(HandshakeAction.SendZoneReady, client.SubmitZoneReady(ZoneReady(), 0, 100).Action);
        if (target == ClientHandshakeState.AwaitingZoneReady)
        {
            return client;
        }

        Assert.Equal(HandshakeAction.Completed, client.AcceptZoneData(0).Action);
        if (target == ClientHandshakeState.Active)
        {
            return client;
        }

        client.Close();
        return client;
    }

    /// <summary>Drives a server machine to a state through legal transitions only.</summary>
    internal static ServerHandshake NewServerAt(ServerHandshakeState target)
    {
        var server = NewServer();
        if (target == ServerHandshakeState.AwaitingClientHello)
        {
            return server;
        }

        Assert.Equal(HandshakeAction.SendServerHello, server.AcceptClientHello(Hello(), 0, 100).Action);
        if (target == ServerHandshakeState.AwaitingAuthenticate)
        {
            return server;
        }

        Assert.Equal(HandshakeAction.ProcessAuthentication, server.AcceptAuthenticate(Credentials(), 0, 100).Action);
        Assert.Equal(HandshakeAction.SendAuthResult, server.SubmitAuthResult(AuthSuccess(), 0, 100).Action);
        if (target == ServerHandshakeState.AwaitingSelectCharacter)
        {
            return server;
        }

        Assert.Equal(HandshakeAction.SendContentManifest, server.AcceptSelectCharacter(Selection(), 0, 100).Action);
        if (target == ServerHandshakeState.AwaitingContentAck)
        {
            return server;
        }

        Assert.Equal(HandshakeAction.None, server.AcknowledgeContent(0, 100).Action);
        if (target == ServerHandshakeState.AwaitingZoneReady)
        {
            return server;
        }

        Assert.Equal(HandshakeAction.Completed, server.AcceptZoneReady(ZoneReady(), 0).Action);
        if (target == ServerHandshakeState.Active)
        {
            return server;
        }

        server.Close();
        return server;
    }
}
