using CryBits.Content.Assets;
using CryBits.Content.Tests.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Assets;

/// <summary>Verifies asset descriptors and the immutable asset catalog.</summary>
public sealed class AssetTests
{
    /// <summary>An asset descriptor preserves every value.</summary>
    [Fact]
    public void Asset_descriptor_preserves_values()
    {
        var descriptor = DefinitionTestData.CreateAsset();

        Assert.Equal(DefinitionTestData.AssetId, descriptor.Id);
        Assert.Equal(AssetKind.Animation, descriptor.Kind);
        Assert.Equal(ContentHash.FromUtf8("content-test-asset"), descriptor.ContentHash);
        Assert.Equal(64, descriptor.Width);
        Assert.Equal(32, descriptor.Height);
        Assert.Equal(16, descriptor.PivotX);
        Assert.Equal(24, descriptor.PivotY);
        Assert.Equal(2, descriptor.AtlasPage);
        Assert.Equal(2, descriptor.Frames.Length);
        Assert.Equal(new AnimationFrame(32, 0, 32, 32, 6), descriptor.Frames[1]);
        Assert.Equal(4, descriptor.Frames[0].DurationTicks);
    }

    /// <summary>Omitted frames are stored as an empty array, not a default array.</summary>
    [Fact]
    public void Asset_descriptor_frames_default_to_empty()
    {
        var descriptor = new AssetDescriptor(
            DefinitionTestData.AssetId,
            AssetKind.Texture,
            ContentHash.FromUtf8("texture"),
            32,
            32,
            0,
            0,
            0
        );

        Assert.False(descriptor.Frames.IsDefault);
        Assert.Empty(descriptor.Frames);
    }

    /// <summary>An asset descriptor rejects the empty identity sentinel.</summary>
    [Fact]
    public void Asset_descriptor_rejects_empty_identity()
    {
        Assert.Throws<ArgumentException>(() =>
            new AssetDescriptor(AssetId.Empty, AssetKind.Texture, ContentHash.FromUtf8("texture"), 32, 32, 0, 0, 0)
        );
    }

    /// <summary>An asset descriptor rejects an empty content hash.</summary>
    [Fact]
    public void Asset_descriptor_rejects_empty_content_hash()
    {
        Assert.Throws<ArgumentException>(() =>
            new AssetDescriptor(DefinitionTestData.AssetId, AssetKind.Texture, ContentHash.Empty, 32, 32, 0, 0, 0)
        );
    }

    /// <summary>An asset descriptor rejects negative size, pivot, and atlas page values.</summary>
    [Fact]
    public void Asset_descriptor_rejects_negative_metadata()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AssetDescriptor(
                DefinitionTestData.AssetId,
                AssetKind.Texture,
                ContentHash.FromUtf8("texture"),
                -1,
                32,
                0,
                0,
                0
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AssetDescriptor(
                DefinitionTestData.AssetId,
                AssetKind.Texture,
                ContentHash.FromUtf8("texture"),
                32,
                -1,
                0,
                0,
                0
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AssetDescriptor(
                DefinitionTestData.AssetId,
                AssetKind.Texture,
                ContentHash.FromUtf8("texture"),
                32,
                32,
                -1,
                0,
                0
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AssetDescriptor(
                DefinitionTestData.AssetId,
                AssetKind.Texture,
                ContentHash.FromUtf8("texture"),
                32,
                32,
                0,
                -1,
                0
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AssetDescriptor(
                DefinitionTestData.AssetId,
                AssetKind.Texture,
                ContentHash.FromUtf8("texture"),
                32,
                32,
                0,
                0,
                -1
            )
        );
    }

    /// <summary>Animation frames must have positive dimensions, duration, and a valid origin.</summary>
    [Fact]
    public void Asset_descriptor_rejects_invalid_frames()
    {
        static AssetDescriptor Create(AnimationFrame frame) =>
            new(
                DefinitionTestData.AssetId,
                AssetKind.Animation,
                ContentHash.FromUtf8("animation"),
                32,
                32,
                0,
                0,
                0,
                [frame]
            );

        Assert.Throws<ArgumentException>(() => Create(new AnimationFrame(0, 0, 0, 32, 1)));
        Assert.Throws<ArgumentException>(() => Create(new AnimationFrame(0, 0, 32, 0, 1)));
        Assert.Throws<ArgumentException>(() => Create(new AnimationFrame(0, 0, 32, 32, 0)));
        Assert.Throws<ArgumentException>(() => Create(new AnimationFrame(-1, 0, 32, 32, 1)));
        Assert.Throws<ArgumentException>(() => Create(new AnimationFrame(0, -1, 32, 32, 1)));
        Assert.Throws<ArgumentException>(() => Create(new AnimationFrame(1, 0, 32, 32, 1)));
        Assert.Throws<ArgumentException>(() => Create(new AnimationFrame(0, 1, 32, 32, 1)));
    }

    /// <summary>A frame may exceed an unknown sheet size for non-visual assets.</summary>
    [Fact]
    public void Asset_descriptor_allows_frames_when_sheet_size_is_unknown()
    {
        var descriptor = new AssetDescriptor(
            DefinitionTestData.AssetId,
            AssetKind.Font,
            ContentHash.FromUtf8("font"),
            0,
            0,
            0,
            0,
            0,
            [new AnimationFrame(0, 0, 32, 32, 1)]
        );

        Assert.Single(descriptor.Frames);
    }

    /// <summary>The catalog looks up descriptors by identity.</summary>
    [Fact]
    public void Asset_catalog_looks_up_by_identity()
    {
        var first = DefinitionTestData.CreateAsset(DefinitionTestData.AssetId);
        var second = DefinitionTestData.CreateAsset(DefinitionTestData.OtherAssetId);
        var catalog = new AssetCatalog([first, second]);

        Assert.Equal(2, catalog.Count);
        Assert.Same(first, catalog.Get(DefinitionTestData.AssetId));
        Assert.Same(second, catalog.Get(DefinitionTestData.OtherAssetId));
        Assert.True(catalog.TryGet(DefinitionTestData.AssetId, out var found));
        Assert.Same(first, found);
    }

    /// <summary>The catalog exposes entries in deterministic identity order.</summary>
    [Fact]
    public void Asset_catalog_iterates_in_identity_order()
    {
        var low = new AssetId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var middle = new AssetId(Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var high = new AssetId(Guid.Parse("00000000-0000-0000-0000-000000000003"));

        var catalog = new AssetCatalog([
            DefinitionTestData.CreateAsset(high),
            DefinitionTestData.CreateAsset(low),
            DefinitionTestData.CreateAsset(middle),
        ]);

        Assert.Equal(3, catalog.All.Length);
        Assert.Equal(low, catalog.All[0].Id);
        Assert.Equal(middle, catalog.All[1].Id);
        Assert.Equal(high, catalog.All[2].Id);
    }

    /// <summary>The items surface exposes the same deterministic order as the span surface.</summary>
    [Fact]
    public void Asset_catalog_items_match_all_order()
    {
        var low = new AssetId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var high = new AssetId(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        var forward = new AssetCatalog([DefinitionTestData.CreateAsset(low), DefinitionTestData.CreateAsset(high)]);
        var reversed = new AssetCatalog([DefinitionTestData.CreateAsset(high), DefinitionTestData.CreateAsset(low)]);

        Assert.Equal(low, forward.Items[0].Id);
        Assert.Equal(high, forward.Items[1].Id);
        Assert.Equal(forward.Items.Select(asset => asset.Id), reversed.Items.Select(asset => asset.Id));
        Assert.Empty(AssetCatalog.Empty.Items);
    }

    /// <summary>A missing identity returns false and no descriptor.</summary>
    [Fact]
    public void Asset_catalog_reports_missing_identity()
    {
        var catalog = new AssetCatalog([DefinitionTestData.CreateAsset()]);

        Assert.False(catalog.TryGet(DefinitionTestData.OtherAssetId, out var descriptor));
        Assert.Null(descriptor);
        Assert.Throws<KeyNotFoundException>(() => catalog.Get(DefinitionTestData.OtherAssetId));
    }

    /// <summary>Duplicate identities are rejected at construction.</summary>
    [Fact]
    public void Asset_catalog_rejects_duplicate_identities()
    {
        var first = DefinitionTestData.CreateAsset();
        var duplicate = DefinitionTestData.CreateAsset();

        var exception = Assert.Throws<ArgumentException>(() => new AssetCatalog([first, duplicate]));
        Assert.Contains("Duplicate asset id", exception.Message);
    }

    /// <summary>Null entries are rejected at construction.</summary>
    [Fact]
    public void Asset_catalog_rejects_null_entries()
    {
        Assert.Throws<ArgumentException>(() => new AssetCatalog([null!]));
        Assert.Throws<ArgumentNullException>(() => new AssetCatalog(null!));
    }

    /// <summary>The empty catalog is usable.</summary>
    [Fact]
    public void Asset_catalog_empty_is_usable()
    {
        Assert.Equal(0, AssetCatalog.Empty.Count);
        Assert.True(AssetCatalog.Empty.All.IsEmpty);
        Assert.False(AssetCatalog.Empty.TryGet(DefinitionTestData.AssetId, out _));
    }
}
