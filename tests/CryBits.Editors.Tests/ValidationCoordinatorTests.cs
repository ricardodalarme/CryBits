using CryBits.Content.Workspace.Validation;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// Background validation cancellation and newest-result-wins behavior.
/// </summary>
public sealed class ValidationCoordinatorTests
{
    [Fact]
    public async Task SupersededRequest_DoesNotPublishItsResult()
    {
        using var coordinator = new EditorValidationCoordinator();
        var result = await ValidationResultAsync();
        var published = new List<string>();
        var gate = new TaskCompletionSource<WorkspaceValidationResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = coordinator.ValidateAsync(
            async ct =>
            {
                await gate.Task.WaitAsync(ct);
                return result;
            },
            _ => published.Add("first"),
            TestContext.Current.CancellationToken);

        var second = coordinator.ValidateAsync(
            _ => Task.FromResult(result),
            _ => published.Add("second"),
            TestContext.Current.CancellationToken);

        var secondResult = await second;
        gate.TrySetResult(result);

        Assert.Same(result, secondResult);
        Assert.Null(await first);
        Assert.Equal(["second"], published);
    }

    [Fact]
    public async Task Cancel_PreventsThePendingResult()
    {
        using var coordinator = new EditorValidationCoordinator();
        var result = await ValidationResultAsync();
        var published = new List<string>();

        var pending = coordinator.ValidateAsync(
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return result;
            },
            _ => published.Add("late"),
            TestContext.Current.CancellationToken);

        coordinator.Cancel();

        Assert.Null(await pending);
        Assert.Empty(published);
    }

    private static async Task<WorkspaceValidationResult> ValidationResultAsync()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        return await session.ValidateAsync(TestContext.Current.CancellationToken);
    }
}
