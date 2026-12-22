using CryBits.Core.Hashing;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using ProtocolErrorCode = CryBits.Networking.Errors.ProtocolErrorCode;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>Version, schema, and capability compatibility rules.</summary>
public sealed class ProtocolCompatibilityTests
{
    private static readonly ContentHash SchemaA = ContentHash.FromUtf8("schema-a");
    private static readonly ContentHash SchemaB = ContentHash.FromUtf8("schema-b");

    [Fact]
    public void Check_IdenticalPeers_IsCompatible()
    {
        CompatibilityResult result = ProtocolCompatibility.Check(
            new ProtocolVersion(1, 0),
            new ProtocolVersion(1, 0),
            SchemaA,
            SchemaA,
            0,
            0);

        Assert.Equal(CompatibilityResult.Compatible, result);
    }

    [Fact]
    public void Check_MajorMismatch_IsFatal()
    {
        CompatibilityResult result = ProtocolCompatibility.Check(
            new ProtocolVersion(2, 0),
            new ProtocolVersion(1, 0),
            SchemaA,
            SchemaA,
            0,
            0);

        Assert.Equal(CompatibilityResult.MajorMismatch, result);
    }

    [Fact]
    public void Check_SchemaMismatch_IsFatal()
    {
        CompatibilityResult result = ProtocolCompatibility.Check(
            new ProtocolVersion(1, 0),
            new ProtocolVersion(1, 0),
            SchemaA,
            SchemaB,
            0,
            0);

        Assert.Equal(CompatibilityResult.SchemaMismatch, result);
    }

    [Fact]
    public void Check_MinorMismatch_WithMatchingSchema_IsCompatible()
    {
        CompatibilityResult result = ProtocolCompatibility.Check(
            new ProtocolVersion(1, 3),
            new ProtocolVersion(1, 0),
            SchemaA,
            SchemaA,
            0,
            0);

        Assert.Equal(CompatibilityResult.Compatible, result);
    }

    [Theory]
    [InlineData(1ul, 0ul)]
    [InlineData(1ul | 4ul, 1ul)]
    [InlineData(ulong.MaxValue, 0ul)]
    public void Check_MissingRequiredCapability_IsReported(ulong required, ulong advertised)
    {
        CompatibilityResult result = ProtocolCompatibility.Check(
            new ProtocolVersion(1, 0),
            new ProtocolVersion(1, 0),
            SchemaA,
            SchemaA,
            required,
            advertised);

        Assert.Equal(CompatibilityResult.MissingCapability, result);
    }

    [Fact]
    public void Check_ExtraCapabilities_AreCompatible()
    {
        CompatibilityResult result = ProtocolCompatibility.Check(
            new ProtocolVersion(1, 0),
            new ProtocolVersion(1, 0),
            SchemaA,
            SchemaA,
            2,
            2 | 4 | 8);

        Assert.Equal(CompatibilityResult.Compatible, result);
    }

    [Fact]
    public void CheckCapabilities_OnlyComparesCapabilities()
    {
        Assert.Equal(CompatibilityResult.Compatible, ProtocolCompatibility.CheckCapabilities(0, 0));
        Assert.Equal(CompatibilityResult.Compatible, ProtocolCompatibility.CheckCapabilities(1, 1 | 2));
        Assert.Equal(CompatibilityResult.MissingCapability, ProtocolCompatibility.CheckCapabilities(2, 1));
    }

    [Fact]
    public void ToRejection_MajorMismatch_IsVersionMismatch()
    {
        var error = ProtocolCompatibility.ToRejection(CompatibilityResult.MajorMismatch);

        Assert.Equal(ProtocolErrorCode.VersionMismatch, error.Code);
        Assert.Contains("major version", error.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ToRejection_SchemaMismatch_IsSchemaMismatchWithBuildText()
    {
        var error = ProtocolCompatibility.ToRejection(CompatibilityResult.SchemaMismatch);

        Assert.Equal(ProtocolErrorCode.SchemaMismatch, error.Code);
        Assert.Contains("Update required", error.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ToRejection_MissingCapability_IsVersionMismatch()
    {
        var error = ProtocolCompatibility.ToRejection(CompatibilityResult.MissingCapability);

        Assert.Equal(ProtocolErrorCode.VersionMismatch, error.Code);
        Assert.Contains("capability", error.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ToRejection_Compatible_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ProtocolCompatibility.ToRejection(CompatibilityResult.Compatible));
    }

    [Fact]
    public void FormatMissingCapabilities_ReportsTheUncoveredBits()
    {
        Assert.Equal("0x0000000000000004", ProtocolCompatibility.FormatMissingCapabilities(4 | 1, 1));
    }
}
