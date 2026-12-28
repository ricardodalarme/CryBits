using CryBits.Core.Hashing;
using CryBits.Testing.Hashing;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>The schema part of a harness state hash.</summary>
public sealed class HarnessSchemaHashesTests
{
    [Fact]
    public void Schema_hashes_are_stable_and_version_sensitive()
    {
        var componentSchema = HarnessSchemaHashes.ComponentSchemaHash();

        Assert.Equal(componentSchema, HarnessSchemaHashes.ComponentSchemaHash());
        Assert.NotEqual(ContentHash.Empty, componentSchema);

        var current = HarnessSchemaHashes.Capture(HarnessFixtures.Content());
        var next = HarnessSchemaHashes.Capture(
            HarnessFixtures.Content(
                schemaVersion: new Content.Catalogs.ContentSchemaVersion(
                    Content.Catalogs.ContentSchemaVersion.Current.Value + 1
                )
            )
        );

        Assert.Equal(current.ComponentSchema, next.ComponentSchema);
        Assert.NotEqual(current.ContentSchema, next.ContentSchema);
        Assert.NotEqual(current.Combined, next.Combined);
    }
}
