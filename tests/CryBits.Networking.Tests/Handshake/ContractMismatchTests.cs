using CryBits.Core.Hashing;
using CryBits.Networking.Errors;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;

namespace CryBits.Networking.Tests.Handshake;

public sealed class ContractMismatchTests
{
    [Fact]
    public void ADevelopmentBuild_NamesTheFirstDifference()
    {
        var server = new ServerHandshake(HandshakeTestData.ServerOptions() with { Contract = NetworkContract.Summary });
        var theirs = NetworkContract.Summary.SetItem(0, "message net.client_hello 00000000");

        var step = server.AcceptClientHello(
            HandshakeTestData.Hello(schemaHash: ContentHash.FromUtf8("other build")) with { Contract = theirs },
            0,
            100);

        Assert.Equal(ProtocolErrorCode.SchemaMismatch, step.Error!.Value.Code);
        var shown = ProtocolRejection.FromMessage(step.Error!.Value.ToMessage()).Detail;
        Assert.Contains("client has 'message net.client_hello 00000000'", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void AHelloWithItsContract_FitsTheControlChannel()
    {
        var hello = HandshakeTestData.Hello() with { Contract = NetworkContract.Summary };
        var writer = new System.Buffers.ArrayBufferWriter<byte>();

        Assert.True(MessageRegistry.TryWrite(MessageIds.ClientHello, hello, writer));
        Assert.True(writer.WrittenCount < 16 * 1024, $"{writer.WrittenCount} bytes");
    }

    [Fact]
    public void Summary_NamesEveryMessageOnce()
    {
        Assert.Equal(NetworkContract.Summary.Length, NetworkContract.Summary.Distinct().Count());
        Assert.All(MessageRegistry.Messages, message => Assert.Contains(
            NetworkContract.Summary,
            line => line.StartsWith($"message {message.Name} ", StringComparison.Ordinal)));
    }

    [Fact]
    public void APeersEntry_IsCutBeforeItIsEchoed()
    {
        var theirs = NetworkContract.Summary.SetItem(0, new string('x', 4000));

        var shown = NetworkContract.DescribeDifference(NetworkContract.Summary, theirs)!;

        Assert.DoesNotContain(new string('x', 81), shown, StringComparison.Ordinal);
        Assert.True(shown.Length < 250, $"{shown.Length} characters");
    }

    [Fact]
    public void EveryMessageLine_CarriesItsChannel() => Assert.All(
        MessageRegistry.Messages,
        message => Assert.Contains(
            NetworkContract.Lines,
            line => line.StartsWith($"message {message.Id} {message.Name} ", StringComparison.Ordinal)
                && line.EndsWith($" on {MessageChannels.Of(message.Id)}", StringComparison.Ordinal)));
}
