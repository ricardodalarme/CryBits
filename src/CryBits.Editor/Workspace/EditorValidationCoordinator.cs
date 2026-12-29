using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Pipeline.Workspace.Validation;

namespace CryBits.Editor.Workspace;

/// <summary>
/// Runs background workspace validation and returns only the newest result.
/// </summary>
/// <remarks>
/// <para>
/// A newer request cancels the previous one and bumps a generation. A result that arrives after a
/// newer request started is discarded, so a slow validation can never overwrite the diagnostics of a
/// newer draft. Cancellation is a normal outcome and never becomes a visible error.
/// </para>
/// <para>
/// The pending cancellation source is owned by its request. A superseding request only signals
/// cancellation and tolerates an already-disposed source, so a response cannot dispose the token source
/// while a peer is still cancelling it. The coordinator never captures the caller's synchronization
/// context; the caller applies the returned result on its own thread.
/// </para>
/// </remarks>
public sealed class EditorValidationCoordinator : IDisposable
{
    private readonly Lock _sync = new();

    [SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Owned and disposed by its ValidateAsync request; Cancel only signals it."
    )]
    private CancellationTokenSource? _pending;
    private int _generation;
    private bool _disposed;

    /// <summary>Validates one draft and returns the newest result.</summary>
    /// <param name="validate">The validation operation.</param>
    /// <param name="ct">The caller's cancellation token.</param>
    /// <param name="debounce">The delay before the pass starts; zero validates immediately.</param>
    /// <returns>The current result, or <see langword="null"/> when the request was superseded or cancelled.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="validate"/> is <see langword="null"/>.</exception>
    public async Task<WorkspaceValidationResult?> ValidateAsync(
        Func<CancellationToken, Task<WorkspaceValidationResult>> validate,
        TimeSpan debounce = default,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(validate);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var generation = Interlocked.Increment(ref _generation);
        var current = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationTokenSource? previous;
        lock (_sync)
        {
            previous = _pending;
            _pending = current;
        }

        CancelQuietly(previous);

        try
        {
            if (debounce > TimeSpan.Zero)
            {
                await Task.Delay(debounce, current.Token).ConfigureAwait(false);
            }

            var result = await validate(current.Token).ConfigureAwait(false);
            return generation == Volatile.Read(ref _generation) && !current.IsCancellationRequested ? result : null;
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_pending, current))
                {
                    _pending = null;
                }
            }

            DisposeQuietly(current);
        }
    }

    /// <summary>Cancels the pending validation, if any.</summary>
    public void Cancel()
    {
        CancellationTokenSource? pending;
        lock (_sync)
        {
            Interlocked.Increment(ref _generation);
            pending = _pending;
            _pending = null;
        }

        CancelQuietly(pending);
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

    private static void CancelQuietly(CancellationTokenSource? source)
    {
        if (source is null)
        {
            return;
        }

        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The owning request already completed and disposed the source.
        }
    }

    private static void DisposeQuietly(CancellationTokenSource source)
    {
        try
        {
            source.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // A concurrent cancel already disposed the source.
        }
    }
}
