using System.Reflection;
using CryBits.CodeGen.Tests.Harness;
using CryBits.Core.Hashing;

namespace CryBits.CodeGen.Tests;

/// <summary>End-to-end fixture for the W5-C handshake and auth schemas.</summary>
public sealed class ProtocolHandshakeFixtureTests
{
    private const string Driver = "CryBits.CodeGen.Tests.Generated.HandshakeDriver";
    private const string MessagesNamespace = "CryBits.Networking.Messages.";

    private static readonly Lazy<GeneratorRun> LazyRun = new Lazy<GeneratorRun>(
        () => GeneratorHarness.Run(
            ("protocol/auth.cbs", TestSchemas.HandshakeAuth),
            ("protocol/common.cbs", TestSchemas.HandshakeCommon),
            ("protocol/handshake.cbs", TestSchemas.HandshakeMessages)));

    private static readonly Lazy<CompiledProtocol> LazyProtocol = new Lazy<CompiledProtocol>(
        () => CompiledProtocol.Create(Run.Source, TestSchemas.HandshakeDriver));

    private static GeneratorRun Run => LazyRun.Value;

    private static CompiledProtocol Protocol => LazyProtocol.Value;

    [Fact]
    public void HandshakeSchemas_AreCleanAndCompile()
    {
        Assert.Empty(Run.Diagnostics);
        Assert.Empty(
            Protocol.Diagnostics.Where(static diagnostic => diagnostic.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning));
        Assert.Contains("public readonly struct CharacterSummary", Run.Source, StringComparison.Ordinal);
        Assert.Contains("public ContentHash SchemaHash { get; }", Run.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void HandshakeSchema_UsesContentHashForHashes()
    {
        Type clientHello = Protocol.Payload("ClientHello");
        Assert.Equal("CryBits.Core.Hashing.ContentHash", clientHello.GetProperty("SchemaHash")!.PropertyType.FullName);
        Assert.Equal("CryBits.Networking.Messages.ProtocolVersion", clientHello.GetProperty("Version")!.PropertyType.FullName);

        Type serverHello = Protocol.Payload("ServerHello");
        Assert.Equal("CryBits.Core.Hashing.ContentHash", serverHello.GetProperty("ContentManifestHash")!.PropertyType.FullName);

        Type authResult = Protocol.Payload("AuthResult");
        Assert.Equal("CryBits.Networking.Messages.CharacterSummary[]", authResult.GetProperty("Characters")!.PropertyType.FullName);
    }

    [Fact]
    public void AuthResult_RoundTripsEightCharacterSummaries()
    {
        var payload = (byte[])Protocol.Invoke(Driver, "EncodeAuthResult")!;
        object decoded = Protocol.Invoke(Driver, "DecodeAuthResult", payload)!;

        Assert.Equal(new Guid("ffffffff-1111-2222-3333-444444444444"), Protocol.ReadProperty(decoded, "AccountId"));
        Assert.Equal((ushort)0, Protocol.ReadProperty(decoded, "ErrorCode"));

        var characters = (Array)Protocol.ReadProperty(decoded, "Characters")!;
        Assert.Equal(8, characters.Length);

        object first = characters.GetValue(0)!;
        Assert.Equal("hero0", Protocol.ReadProperty(first, "Name"));
        Assert.Equal((ushort)10, Protocol.ReadProperty(first, "Level"));
        Assert.Equal(
            new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            Protocol.ReadProperty(first, "ClassId"));

        object last = characters.GetValue(7)!;
        Assert.Equal("hero7", Protocol.ReadProperty(last, "Name"));
        Assert.Equal((ushort)17, Protocol.ReadProperty(last, "Level"));
    }

    [Fact]
    public void ContentManifest_RoundTripsContentHash()
    {
        var payload = (byte[])Protocol.Invoke(Driver, "EncodeContentManifest")!;
        object decoded = Protocol.Invoke(Driver, "DecodeContentManifest", payload)!;

        Assert.Equal(12u, Protocol.ReadProperty(decoded, "AssetCount"));
        Assert.Equal(ContentHash.FromUtf8("manifest"), Protocol.ReadProperty(decoded, "ManifestHash"));
        Assert.Equal(
            new Guid("12345678-1111-2222-3333-444444444444"),
            Protocol.ReadProperty(decoded, "ContentRevision"));
    }

    [Fact]
    public void MessageChannels_ReportsSchemaChannels()
    {
        Assert.Equal("Control", Protocol.Invoke(Driver, "ClientHelloChannel"));
        Assert.Equal("Bulk", Protocol.Invoke(Driver, "ContentManifestChannel"));
        Assert.Equal("none", Protocol.Invoke(Driver, "UnknownChannel"));
    }

    [Fact]
    public void ProtocolSchemaHash_IsDefined()
    {
        var hash = (ContentHash)Protocol.ReadStaticField(MessagesNamespace + "ProtocolSchema", "Hash")!;

        Assert.NotEqual(ContentHash.Empty, hash);
        Assert.Equal(64, hash.ToHex().Length);
    }
}
