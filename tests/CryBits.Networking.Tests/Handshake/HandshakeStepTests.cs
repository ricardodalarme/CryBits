using CryBits.Networking.Handshake;
using ProtocolRejection = CryBits.Networking.Errors.ProtocolRejection;
using ProtocolErrorCode = CryBits.Networking.Errors.ProtocolErrorCode;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>The transport-facing shape of a handshake step.</summary>
public sealed class HandshakeStepTests
{
    [Fact]
    public void IsTerminal_CoversRejectAndTerminateOnly()
    {
        var rejection = new ProtocolRejection(ProtocolErrorCode.InvalidState, "local violation");

        Assert.True(new HandshakeStep(HandshakeAction.Reject, rejection).IsTerminal);
        Assert.True(new HandshakeStep(HandshakeAction.Terminated, rejection).IsTerminal);
        Assert.False(HandshakeStep.Continue.IsTerminal);
        Assert.False(new HandshakeStep(HandshakeAction.Completed, null).IsTerminal);
        Assert.False(new HandshakeStep(HandshakeAction.SendAuthResult, null) { CloseAfterSend = true }.IsTerminal);
    }

    [Fact]
    public void CloseAfterSend_IsOffByDefault()
    {
        Assert.False(HandshakeStep.Continue.CloseAfterSend);
        Assert.False(new HandshakeStep(HandshakeAction.SendAuthResult, null).CloseAfterSend);
        Assert.True(new HandshakeStep(HandshakeAction.SendAuthResult, null) { CloseAfterSend = true }.CloseAfterSend);
    }
}
