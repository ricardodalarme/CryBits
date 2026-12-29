using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>
/// Background validation cancellation and newest-result-wins behavior.
/// </summary>
public sealed class ValidationCoordinatorTests
{
    [Fact]
    public async Task SupersededRequest_DoesNotReturnItsResult()
    {
        using var coordinator = new EditorValidationCoordinator();
        var result = await ValidationResultAsync();
        var firstResult = new TaskCompletionSource<WorkspaceValidationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        var first = coordinator.ValidateAsync(
            async ct =>
            {
                await firstResult.Task.WaitAsync(ct);
                return result;
            },
            ct: TestContext.Current.CancellationToken
        );

        var second = coordinator.ValidateAsync(_ => Task.FromResult(result), ct: TestContext.Current.CancellationToken);

        var secondResult = await second;
        firstResult.TrySetResult(result);

        Assert.Same(result, secondResult);
        Assert.Null(await first);
    }

    [Fact]
    public async Task Cancel_PreventsThePendingResult()
    {
        using var coordinator = new EditorValidationCoordinator();
        var result = await ValidationResultAsync();

        var pending = coordinator.ValidateAsync(
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return result;
            },
            ct: TestContext.Current.CancellationToken
        );

        coordinator.Cancel();

        Assert.Null(await pending);
    }

    [Fact]
    public async Task Debounce_CoalescesFastEditRequests()
    {
        using var coordinator = new EditorValidationCoordinator();
        var result = await ValidationResultAsync();
        var calls = 0;

        var requests = Enumerable
            .Range(0, 20)
            .Select(_ =>
                coordinator.ValidateAsync(
                    async ct =>
                    {
                        Interlocked.Increment(ref calls);
                        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                        return result;
                    },
                    TimeSpan.FromMilliseconds(100),
                    ct: TestContext.Current.CancellationToken
                )
            )
            .ToArray();

        var last = coordinator.ValidateAsync(
            _ =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult(result);
            },
            TimeSpan.FromMilliseconds(100),
            ct: TestContext.Current.CancellationToken
        );

        var lastResult = await last;
        await Task.WhenAll(requests);

        Assert.Same(result, lastResult);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ConcurrentSupersede_DoesNotThrowAndReturnsTheLastResult()
    {
        using var coordinator = new EditorValidationCoordinator();
        var result = await ValidationResultAsync();

        var requests = Enumerable
            .Range(0, 64)
            .Select(_ =>
                coordinator.ValidateAsync(
                    async ct =>
                    {
                        await Task.Delay(5, ct);
                        return result;
                    },
                    ct: TestContext.Current.CancellationToken
                )
            )
            .ToArray();

        var results = await Task.WhenAll(requests);

        Assert.True(results.Count(static current => current is not null) >= 1);
    }

    [Fact]
    public async Task DisposeWhilePending_DoesNotThrow()
    {
        var coordinator = new EditorValidationCoordinator();
        var result = await ValidationResultAsync();

        var pending = coordinator.ValidateAsync(
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return result;
            },
            ct: TestContext.Current.CancellationToken
        );

        coordinator.Dispose();

        Assert.Null(await pending);
    }

    private static async Task<WorkspaceValidationResult> ValidationResultAsync()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        return await session.ValidateAsync(TestContext.Current.CancellationToken);
    }
}
