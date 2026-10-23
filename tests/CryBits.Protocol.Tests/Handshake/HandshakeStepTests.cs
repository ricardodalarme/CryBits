using CryBits.Protocol.Handshake;
using ProtocolRejection = CryBits.Protocol.Errors.ProtocolRejection;
using ProtocolErrorCode = CryBits.Protocol.Errors.ProtocolErrorCode;

namespace CryBits.Protocol.Tests.Handshake;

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
