using CryBits.Content.Service.Contracts;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// Gateway policy: live revision resolution, conflict translation, validation surfacing, and mapping.
/// </summary>
public sealed class ContentServiceGatewayTests
{
    [Fact]
    public async Task PublishConflict_IsTranslatedToTheEditorConflict()
    {
        var transport = new FakeContentServiceTransport { ConflictOnPublish = true };
        using var gateway = new ContentServiceGateway(transport);

        await Assert.ThrowsAsync<EditorContentConflictException>(
            () => gateway.PublishDraftAsync(
                EditorTestData.BaseRevision,
                ContentRevision.Empty,
                [],
                [],
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenLive_RejectsAnInvalidLiveRevision()
    {
        var transport = new FakeContentServiceTransport();
        transport.LiveRecords.Add(
            new EditorRevisionRecord(
                ContentRevision.Empty,
                ContentRevision.Empty,
                "Live",
                "report",
                "test-editor",
                "2026-01-01T00:00:00Z",
                true));
        using var gateway = new ContentServiceGateway(transport);

        var exception = await Assert.ThrowsAsync<EditorContentServiceException>(
            () => gateway.OpenBaseAsync(ContentRevision.Empty, TestContext.Current.CancellationToken));

        Assert.Equal(ContentServiceErrorCodes.InvalidArgument, exception.ErrorCode);
    }

    [Fact]
    public async Task OpenBase_ReportsABundleDecodeFailure()
    {
        var transport = new FakeContentServiceTransport { BundleBytes = [1, 2, 3, 4] };
        using var gateway = new ContentServiceGateway(transport);

        var exception = await Assert.ThrowsAsync<EditorContentServiceException>(
            () => gateway.OpenBaseAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken));

        Assert.Contains("bundle", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListRevisions_ReturnsTheTransportRecords()
    {
        var transport = new FakeContentServiceTransport();
        transport.Records.Add(
            new EditorRevisionRecord(
                EditorTestData.BaseRevision,
                ContentRevision.Empty,
                "Live",
                "report-live",
                "test-editor",
                "2026-01-01T00:00:00Z",
                true));
        using var gateway = new ContentServiceGateway(transport);

        var records = await gateway.ListRevisionsAsync(10, TestContext.Current.CancellationToken);

        var record = Assert.Single(records);
        Assert.Equal(EditorTestData.BaseRevision, record.Revision);
        Assert.True(record.IsLive);
    }

    [Fact]
    public async Task ServiceValidationErrors_BlockBeforePublishAndCarryDiagnostics()
    {
        var transport = new FakeContentServiceTransport
        {
            Diagnostics =
            [
                new Diagnostic("content.test.blocked", DiagnosticSeverity.Error, "Blocked.", "map/test"),
            ],
        };
        using var gateway = new ContentServiceGateway(transport);

        var exception = await Assert.ThrowsAsync<EditorContentValidationException>(
            () => gateway.PublishDraftAsync(
                EditorTestData.BaseRevision,
                ContentRevision.Empty,
                [],
                [],
                TestContext.Current.CancellationToken));

        Assert.Single(exception.Diagnostics);
        Assert.Equal(0, transport.PublishCalls);
    }

    [Fact]
    public async Task ValidationFailedPublishResponse_RefetchesAndReturnsDiagnostics()
    {
        var transport = new FakeContentServiceTransport { ValidationFailedOnPublish = true };
        transport.ValidationReports.Enqueue([]);
        transport.ValidationReports.Enqueue(
        [
            new Diagnostic("content.test.publish-blocked", DiagnosticSeverity.Error, "Blocked on publish.", "map/test"),
        ]);
        using var gateway = new ContentServiceGateway(transport);

        var exception = await Assert.ThrowsAsync<EditorContentValidationException>(
            () => gateway.PublishDraftAsync(
                EditorTestData.BaseRevision,
                ContentRevision.Empty,
                [],
                [],
                TestContext.Current.CancellationToken));

        Assert.Single(exception.Diagnostics);
        Assert.Equal("content.test.publish-blocked", exception.Diagnostics[0].Code);
    }

    [Fact]
    public void Mapping_ParsesRevisionStatusAndSeverity()
    {
        var record = ContentServiceMapping.ToRecord(
            new RevisionMessage
            {
                Revision = "aaaaaaaa-0000-0000-0000-000000000001",
                ParentRevision = "not-a-guid",
                Status = RevisionStatus.Live,
                ValidationReportHash = "report",
                CreatedBy = "author",
                CreatedAt = "2026-01-01T00:00:00Z",
            });

        Assert.Equal(
            Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
            record.Revision.Value);
        Assert.Equal(ContentRevision.Empty, record.ParentRevision);
        Assert.Equal("Live", record.Status);
        Assert.True(record.IsLive);
        Assert.Equal(ContentRevision.Empty, ContentServiceMapping.ParseRevision("not-a-guid"));

        var diagnostic = ContentServiceMapping.ToDiagnostic(
            new DiagnosticMessage
            {
                Code = "content.test",
                Severity = "error",
                Message = "Bad.",
                Source = "map/test",
            });

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("map/test", diagnostic.Source);
    }
}
