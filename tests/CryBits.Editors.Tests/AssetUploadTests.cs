using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The pre-publish asset upload step: missing detection, streaming with hash verification, per-asset
/// status, failure isolation, and retry.
/// </summary>
public sealed class AssetUploadTests
{
    private static readonly ContentHash TextureHash = ContentHash.FromUtf8("tileset");
    private static readonly ContentHash IconHash = ContentHash.FromUtf8("icon");

    [Fact]
    public async Task UploadMissing_UploadsOnlyThePayloadsTheServiceLacks()
    {
        var payloads = new EditorAssetPayloadStore();
        payloads.Register("tileset"u8);
        payloads.Register("icon"u8);
        var gateway = new FakeContentServiceGateway { TreatAssetsAsStored = false };
        var service = new AssetUploadService(gateway, payloads);

        AssetUploadReport report = await service.UploadMissingAsync(
            [TextureHash, TextureHash, IconHash],
            TestContext.Current.CancellationToken);

        Assert.True(report.Succeeded);
        Assert.Equal(2, report.UploadedCount);
        Assert.Equal(0, report.AlreadyStoredCount);
        Assert.Equal(2, gateway.UploadedAssets.Count);
        Assert.Equal(TextureHash, gateway.UploadedAssets[0].Hash);
        Assert.Equal("tileset"u8.ToArray(), gateway.UploadedAssets[0].Bytes);
        Assert.Equal(IconHash, gateway.UploadedAssets[1].Hash);
    }

    [Fact]
    public async Task UploadMissing_SkipsPayloadsTheServiceAlreadyStores()
    {
        var payloads = new EditorAssetPayloadStore();
        var gateway = new FakeContentServiceGateway { TreatAssetsAsStored = true };
        var service = new AssetUploadService(gateway, payloads);

        AssetUploadReport report = await service.UploadMissingAsync(
            [TextureHash],
            TestContext.Current.CancellationToken);

        Assert.True(report.Succeeded);
        Assert.Equal(0, report.UploadedCount);
        Assert.Equal(1, report.AlreadyStoredCount);
        Assert.Empty(gateway.UploadedAssets);
    }

    [Fact]
    public async Task UploadMissing_ReportsAPayloadTheEditorDoesNotHold()
    {
        var service = new AssetUploadService(
            new FakeContentServiceGateway { TreatAssetsAsStored = false },
            new EditorAssetPayloadStore());

        AssetUploadReport report = await service.UploadMissingAsync(
            [TextureHash],
            TestContext.Current.CancellationToken);

        Assert.False(report.Succeeded);
        AssetUploadOutcome outcome = Assert.Single(report.Assets);
        Assert.Equal(AssetUploadState.MissingPayload, outcome.State);
    }

    [Fact]
    public async Task Upload_RejectsAPayloadThatDoesNotMatchTheDeclaredHash()
    {
        var gateway = new FakeContentServiceGateway();
        var service = new AssetUploadService(gateway, new EditorAssetPayloadStore());

        AssetUploadOutcome outcome = await service.UploadAsync(
            TextureHash,
            new MemoryStream("different bytes"u8.ToArray()),
            TestContext.Current.CancellationToken);

        Assert.Equal(AssetUploadState.HashMismatch, outcome.State);
        Assert.False(outcome.Succeeded);
    }

    [Fact]
    public async Task Upload_ReportsAServiceFailure()
    {
        var gateway = new FakeContentServiceGateway { FailAssetUpload = true };
        var service = new AssetUploadService(gateway, new EditorAssetPayloadStore());

        AssetUploadOutcome outcome = await service.UploadAsync(
            TextureHash,
            new MemoryStream("tileset"u8.ToArray()),
            TestContext.Current.CancellationToken);

        Assert.Equal(AssetUploadState.Failed, outcome.State);
    }

    [Fact]
    public async Task Publish_UploadsRegisteredPayloadsBeforeItStoresTheRevision()
    {
        var payloads = new EditorAssetPayloadStore();
        payloads.Register("tileset"u8);
        payloads.Register("icon"u8);
        var gateway = new FakeContentServiceGateway
        {
            BaseSnapshot = EditorTestData.DefinitionBase(),
            TreatAssetsAsStored = false,
        };
        using var session = new EditorWorkspaceSession(
            EditorTestData.DefinitionBase(),
            gateway,
            "test-editor",
            payloads);
        session.Apply(EditorTestData.LocalizationEdit());

        EditorPublishResult result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        Assert.Equal(2, result.AssetUploads.Length);
        Assert.Equal(2, gateway.UploadedAssets.Count);
        Assert.Equal(1, gateway.PublishCalls);
        Assert.Equal(2, gateway.UploadsAtPublishCall);
        Assert.All(result.AssetUploads, outcome => Assert.Equal(AssetUploadState.Uploaded, outcome.State));
        Assert.Equal([TextureHash, IconHash], gateway.LastAssetHashes.ToArray());
    }

    [Fact]
    public async Task Publish_UploadsImportedPayloadsTheDraftDoesNotReferenceYet()
    {
        var payloads = new EditorAssetPayloadStore();
        var importedHash = payloads.Register("imported-only"u8);
        var gateway = new FakeContentServiceGateway { BaseSnapshot = EditorTestData.DefinitionBase() };
        gateway.MissingAssets.Add(importedHash);
        using var session = new EditorWorkspaceSession(
            EditorTestData.DefinitionBase(),
            gateway,
            "test-editor",
            payloads);
        session.Apply(EditorTestData.LocalizationEdit());

        EditorPublishResult result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        var uploaded = Assert.Single(gateway.UploadedAssets);
        Assert.Equal(importedHash, uploaded.Hash);
        Assert.Contains(
            result.AssetUploads,
            outcome => outcome.Hash == importedHash && outcome.State == AssetUploadState.Uploaded);

        // The imported payload is uploaded, but only the draft's own assets may be declared as the
        // revision's assets.
        Assert.DoesNotContain(importedHash, gateway.LastAssetHashes);
        Assert.Contains(TextureHash, gateway.LastAssetHashes);
        Assert.Contains(IconHash, gateway.LastAssetHashes);
    }

    [Fact]
    public async Task Publish_RefusesToStoreARevisionWhenAPayloadIsMissing()
    {
        var gateway = new FakeContentServiceGateway
        {
            BaseSnapshot = EditorTestData.DefinitionBase(),
            TreatAssetsAsStored = false,
        };
        using var session = new EditorWorkspaceSession(
            EditorTestData.DefinitionBase(),
            gateway,
            "test-editor",
            new EditorAssetPayloadStore());
        session.Apply(EditorTestData.LocalizationEdit());

        EditorPublishResult result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.AssetUploadFailed, result.Outcome);
        Assert.Equal(0, gateway.PublishCalls);
        Assert.True(session.HasChanges);
        Assert.All(result.AssetUploads, outcome => Assert.Equal(AssetUploadState.MissingPayload, outcome.State));
        Assert.Contains("live revision was not touched", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_RetriesAfterATransientUploadFailure()
    {
        var payloads = new EditorAssetPayloadStore();
        payloads.Register("tileset"u8);
        payloads.Register("icon"u8);
        var gateway = new FakeContentServiceGateway
        {
            BaseSnapshot = EditorTestData.DefinitionBase(),
            TreatAssetsAsStored = false,
            FailAssetUpload = true,
        };
        using var session = new EditorWorkspaceSession(
            EditorTestData.DefinitionBase(),
            gateway,
            "test-editor",
            payloads);
        session.Apply(EditorTestData.LocalizationEdit());

        EditorPublishResult failed = await session.PublishAsync(TestContext.Current.CancellationToken);
        Assert.Equal(EditorPublishOutcome.AssetUploadFailed, failed.Outcome);
        Assert.Equal(0, gateway.PublishCalls);
        Assert.True(session.CanUndo);

        gateway.FailAssetUpload = false;
        EditorPublishResult retried = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, retried.Outcome);
        Assert.Equal(2, gateway.UploadedAssets.Count);
        Assert.Equal(1, gateway.PublishCalls);
    }
}
