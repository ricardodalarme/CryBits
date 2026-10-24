using CryBits.Content.Localization;
using CryBits.Content.Workspace.Editing;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The publish, promote, and rollback workflow.
/// </summary>
public sealed class PublishFlowTests
{
    [Fact]
    public async Task Publish_StoresAValidatedRevisionAndLeavesLiveUntouched()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        Assert.True(result.Succeeded);
        Assert.NotNull(result.Revision);
        Assert.Equal("Validated", result.Revision.Status);
        Assert.NotEmpty(result.Revision.ValidationReportHash);
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
        Assert.Single(gateway.LastEdits);
    }

    [Fact]
    public async Task Publish_WithNoChanges_DoesNotCallTheGateway()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.NothingToPublish, result.Outcome);
        Assert.Empty(gateway.LastEdits);
        Assert.Empty(gateway.Published);
    }

    [Fact]
    public async Task Publish_StaleBase_ReturnsConflictAndLeavesLiveUntouched()
    {
        var gateway = new FakeContentServiceGateway { ConflictOnPublish = true };
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Conflict, result.Outcome);
        Assert.Contains("stale", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
        Assert.Empty(gateway.Published);
    }

    [Fact]
    public async Task Publish_CompileFailure_ReturnsFailedAndLeavesLiveUntouched()
    {
        var gateway = new FakeContentServiceGateway { FailPublish = true };
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Failed, result.Outcome);
        Assert.Contains("validation_failed", result.Message, StringComparison.Ordinal);
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
        Assert.Empty(gateway.Published);
    }

    [Fact]
    public async Task Publish_ReplaysOnlyTheEffectiveEditsAfterUndo()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(new SetLocalizationEdit("en", new LocalizationKey("item.other.name"), "Shield"));
        session.Undo();

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        var edit = Assert.Single(gateway.LastEdits);
        Assert.IsType<SetLocalizationEdit>(edit);
        Assert.Equal(EditorTestData.Key, ((SetLocalizationEdit)edit).Key);
    }

    [Fact]
    public async Task Publish_ValidationErrorsBlockBeforeTheGateway()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        var item = new CryBits.Content.Definitions.ItemDefinition
        {
            Id = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition>(
                Guid.Parse("22222222-0000-0000-0000-0000000000ff")),
            Name = new LocalizationKey("item.invalid.name"),
            Icon = new CryBits.Core.Ids.AssetId(Guid.Parse("66666666-0000-0000-0000-0000000000ff")),
            Kind = CryBits.Content.Definitions.ItemKind.Consumable,
            Stackable = true,
            MaxStack = 1,
            Price = 1,
        };
        session.Apply(new AddDefinitionEdit<CryBits.Content.Definitions.ItemDefinition>(item));

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.ValidationBlocked, result.Outcome);
        Assert.NotEmpty(result.Diagnostics);
        Assert.Empty(gateway.Published);
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
    }

    [Fact]
    public async Task Promote_ChangesLiveOnlyThroughTheGateway()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());
        var published = await session.PublishAsync(TestContext.Current.CancellationToken);

        var result = await session.PromoteAsync(published.Revision!.Revision, TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(published.Revision.Revision, gateway.LiveRevision);
        Assert.True(result.Revision!.IsLive);
    }

    [Fact]
    public async Task Rollback_ChangesLiveOnlyThroughTheGateway()
    {
        var gateway = new FakeContentServiceGateway { LiveRevision = EditorTestData.OtherRevision };
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        var result = await session.RollbackAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
        Assert.Equal("Live", result.Revision!.Status);
    }

    [Fact]
    public async Task PromotionFailure_LeavesLiveUntouched()
    {
        var gateway = new FakeContentServiceGateway { FailPromote = true };
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        var result = await session.PromoteAsync(EditorTestData.OtherRevision, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(EditorTestData.BaseRevision, gateway.LiveRevision);
    }
}
