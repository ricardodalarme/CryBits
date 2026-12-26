using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Client.Tests.Connection;

/// <summary>Covers what the client keeps of the reason a server gives for closing a session.</summary>
public sealed class ServerErrorTests
{
    [Fact]
    public async Task The_reason_for_a_closing_session_is_kept_until_the_client_disconnects()
    {
        await using var fixture = await SocialScreenFixture.StartAsync(secondPlayer: false);
        Assert.Null(fixture.Session.Messages.ServerError);

        fixture.Connection.Enqueue(
            MessageIds.ProtocolError,
            MessageChannel.Control,
            new ProtocolError((ushort)ProtocolErrorCode.Internal, "This area had an error and restarted."));
        await fixture.Connection.CloseAsync(CryBits.Networking.Abstractions.TransportCloseReason.Normal);
        await fixture.PumpUntilAsync(
            () => !fixture.Session.IsActive && fixture.Session.Messages.ServerError is not null,
            "the reason never arrived");

        Assert.Equal(ProtocolErrorCode.Internal, fixture.Session.Messages.ServerError);
        await fixture.Session.DisconnectAsync(TestContext.Current.CancellationToken);
        Assert.Null(fixture.Session.Messages.ServerError);
    }
}
