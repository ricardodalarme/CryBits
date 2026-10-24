using CryBits.Content.Workspace.Validation;

namespace CryBits.Editors.Services;

/// <summary>
/// Runs background workspace validation and publishes only the newest result.
/// </summary>
/// <remarks>
/// A newer request cancels the previous one and bumps a generation. A result that arrives after a
/// newer request started is discarded, so a slow validation can never overwrite the diagnostics of a
/// newer draft. Cancellation is a normal outcome and never becomes a visible error.
/// </remarks>
public sealed class EditorValidationCoordinator : IDisposable
{
    private CancellationTokenSource? _pending;
    private int _generation;
    private bool _disposed;

    /// <summary>Validates one draft and publishes the newest result.</summary>
    /// <param name="validate">The validation operation.</param>
    /// <param name="publish">The callback that applies a current result.</param>
    /// <param name="ct">The caller's cancellation token.</param>
    /// <returns>The published result, or <see langword="null"/> when the request was superseded or cancelled.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public async Task<WorkspaceValidationResult?> ValidateAsync(
        Func<CancellationToken, Task<WorkspaceValidationResult>> validate,
        Action<WorkspaceValidationResult> publish,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentNullException.ThrowIfNull(publish);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var generation = Interlocked.Increment(ref _generation);
        var current = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var previous = Interlocked.Exchange(ref _pending, current);
        previous?.Cancel();

        try
        {
            var result = await validate(current.Token).ConfigureAwait(true);
            if (generation == Volatile.Read(ref _generation) && !current.IsCancellationRequested)
            {
                publish(result);
                return result;
            }

            return null;
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, current);
            current.Dispose();
        }
    }

    /// <summary>Cancels the pending validation, if any.</summary>
    public void Cancel()
    {
        Interlocked.Increment(ref _generation);
        var pending = Interlocked.Exchange(ref _pending, null);
        pending?.Cancel();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Cancel();
    }
}
