using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using ProtocolRejection = CryBits.Networking.Errors.ProtocolRejection;
using ProtocolErrorCode = CryBits.Networking.Errors.ProtocolErrorCode;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>
/// Guards the rule that credentials never leave the transport: no rejection
/// detail, no step description, and no wire projection may echo a password.
/// </summary>
public sealed class CredentialRedactionTests
{
    private const string Password = "correct-horse-battery-staple-DO-NOT-LOG";
    private static readonly Guid Nonce = new("99999999-8888-7777-6666-555555555555");

    [Fact]
    public void EveryHandshakeRejection_OmitsThePassword()
    {
        var authenticate = new Authenticate("player-one", Password, Nonce);
        var observations = new List<string>();

        // Client: credentials submitted too early.
        ClientHandshake earlyClient = HandshakeTestData.NewClient();
        Observe(observations, earlyClient.SubmitAuthenticate(authenticate, 0, 100));

        // Client: credentials accepted, then the server refuses authentication.
        ClientHandshake refusedClient = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingAuthResult);
        Observe(observations, refusedClient.AcceptAuthResult(HandshakeTestData.AuthFailure(5), 0, 100));

        // Client: credentials accepted, then the deadline expires.
        ClientHandshake expiredClient = HandshakeTestData.NewClient(deadline: 10);
        expiredClient.Begin();
        expiredClient.AcceptServerHello(HandshakeTestData.ServerHello(), 0, 10);
        expiredClient.SubmitAuthenticate(authenticate, 0, 10);
        Observe(observations, expiredClient.CheckDeadline(10));

        // Server: the same credentials arrive twice.
        ServerHandshake server = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);
        Observe(observations, server.AcceptAuthenticate(authenticate, 0, 100));
        Observe(observations, server.AcceptAuthenticate(authenticate, 0, 100));

        // Server: empty username but a real password.
        ServerHandshake missingUser = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);
        Observe(observations, missingUser.AcceptAuthenticate(new Authenticate(string.Empty, Password, Nonce), 0, 100));

        // Server: empty nonce but a real password.
        ServerHandshake missingNonce = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);
        Observe(observations, missingNonce.AcceptAuthenticate(new Authenticate("player-one", Password, Guid.Empty), 0, 100));

        // Server: authentication started, deadline passes.
        ServerHandshake timedOut = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);
        timedOut.AcceptAuthenticate(authenticate, 0, 50);
        Observe(observations, timedOut.CheckDeadline(60));

        // Peer rejections flow through the machines without echoing local credentials.
        ClientHandshake peerRejectedClient = HandshakeTestData.NewClientAt(ClientHandshakeState.AwaitingAuthResult);
        Observe(observations, peerRejectedClient.AcceptProtocolError(
            new CryBits.Networking.Messages.ProtocolError((ushort)ProtocolErrorCode.AuthFailed, "bad credentials")));

        ServerHandshake peerRejectedServer = HandshakeTestData.NewServerAt(ServerHandshakeState.AwaitingAuthenticate);
        peerRejectedServer.AcceptAuthenticate(authenticate, 0, 100);
        Observe(observations, peerRejectedServer.AcceptProtocolError(
            new CryBits.Networking.Messages.ProtocolError((ushort)ProtocolErrorCode.AuthFailed, "bad credentials")));

        // Wire projections and generated descriptions.
        observations.Add(authenticate.ToString() ?? string.Empty);
        observations.Add(ProtocolRejection.FromMessage(new CryBits.Networking.Messages.ProtocolError(1, "bad frame")).ToString());
        observations.Add(new ProtocolRejection(ProtocolErrorCode.AuthFailed, "Authentication failed.").ToMessage().Detail);

        Assert.NotEmpty(observations);
        foreach (string observation in observations)
        {
            Assert.DoesNotContain(Password, observation, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void GeneratedAuthenticate_DoesNotFormatItsFields()
    {
        var authenticate = new Authenticate("player-one", Password, Nonce);

        string text = authenticate.ToString() ?? string.Empty;

        Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
        Assert.DoesNotContain("player-one", text, StringComparison.Ordinal);
    }

    private static void Observe(List<string> observations, HandshakeStep step)
    {
        observations.Add(step.ToString());

        if (step.Error is { } error)
        {
            observations.Add(error.ToString());
            observations.Add(error.Detail);
            observations.Add(error.ToMessage().Detail);
        }
    }
}
