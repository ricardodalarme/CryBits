using CryBits.Content.Catalogs;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Content;

/// <summary>
/// Keeps one validated, immutable content snapshot published as the live revision.
/// </summary>
/// <remarks>
/// <para>
/// The agent owns the host side of content activation. On startup it reads the live revision, downloads
/// and decodes the bundle, validates the snapshot, and publishes it through
/// <see cref="ContentReadinessState"/>. It then watches the content service, and every live-affecting
/// change is fetched and decoded on a background worker before it is published.
/// </para>
/// <para>
/// Activation is atomic: the readiness state swaps a whole snapshot in one write, so a tick either sees
/// the previous revision or the new one, never a partially updated catalog. A failure at any step —
/// network, bundle hash, decode, or validation — keeps the previous revision live, records a health
/// signal and a metric, and retries with bounded exponential backoff. Nothing is partially activated.
/// </para>
/// <para>
/// The agent never runs work on the tick thread and never touches the database: the worker and the watch
/// loop are plain background tasks, and the only shared state they mutate is the readiness snapshot and
/// the health record.
/// </para>
/// <para>
/// Nothing else is notified. Interest management already derives the revision it simulates from the
/// zone's pinned <c>ZoneState.Content</c>, which the tick pipeline replaces at a tick boundary, so a
/// publish needs no push and the agent owns no observer seam.
/// </para>
/// </remarks>
public sealed class ContentAgent : IContentAgent, IContentAgentHealth, IAsyncDisposable, IDisposable
{
    private readonly ContentReadinessState _readiness;
    private readonly ILiveContentSource _source;
    private readonly IContentBundleDecoder _decoder;
    private readonly ContentAgentOptions _options;
    private readonly ContentAgentMetrics? _metrics;
    private readonly ILogger<ContentAgent> _logger;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly ContentHash _schemaHash;
    private readonly Lock _healthGate = new();
    private readonly TaskCompletionSource _firstAttempt =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ContentAgentHealth _health = ContentAgentHealth.NotReady;
    private CancellationTokenSource? _lifetime;
    private Task? _worker;
    private Task? _watcher;
    private ContentRevision _applied;
    private int _consecutiveFailures;
    private bool _started;
    private bool _disposed;

    /// <summary>Creates the agent.</summary>
    /// <param name="readiness">The live content state the agent publishes into.</param>
    /// <param name="source">The content-service port.</param>
    /// <param name="decoder">The bundle decoder.</param>
    /// <param name="options">The agent configuration.</param>
    /// <param name="metrics">The optional metrics sink.</param>
    /// <param name="logger">The logger. It never receives a token or a peer address.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public ContentAgent(
        ContentReadinessState readiness,
        ILiveContentSource source,
        IContentBundleDecoder decoder,
        ContentAgentOptions options,
        ILogger<ContentAgent> logger,
        ContentAgentMetrics? metrics = null)
    {
        _readiness = readiness ?? throw new ArgumentNullException(nameof(readiness));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _metrics = metrics;
        _schemaHash = ContentSchemaIdentity.Compute(options.SchemaVersion);
    }

    /// <inheritdoc />
    public bool IsReady => _readiness.IsContentReady;

    /// <inheritdoc />
    public ContentRevision LiveRevision => _readiness.ContentRevision;

    /// <inheritdoc />
    public ContentAgentHealth Health => Volatile.Read(ref _health);

    /// <summary>Whether the agent has started and has not stopped.</summary>
    public bool IsActive
    {
        get
        {
            lock (_healthGate)
            {
                return _started;
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// A configured endpoint without a bearer token fails fast: that is a deployment error, not a
    /// transient one. An agent with no endpoint is disabled and leaves content not-ready instead of
    /// failing a host that simply does not run a content service.
    /// </para>
    /// <para>
    /// The first activation attempt is bounded by <see cref="ContentAgentOptions.StartupBudget"/>. A
    /// content service that is unreachable, or a call that hangs until the client deadline, must not
    /// delay the listener bind or fail host startup: startup returns after the budget with content
    /// not-ready and the worker keeps polling.
    /// </para>
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_healthGate)
        {
            if (_started)
            {
                return;
            }

            if (!ValidateConfiguration())
            {
                return;
            }

            _lifetime = new CancellationTokenSource();
            _started = true;
        }

        var token = _lifetime!.Token;
        _worker = Task.Run(() => RunAsync(token), token);
        _watcher = Task.Run(() => WatchAsync(token), token);

        // Startup publishes readiness (or records why it could not) before the host begins accepting
        // sessions, so the entry gate never observes a half-started agent. The wait is bounded: an
        // unreachable service leaves content not-ready instead of delaying the listener bind.
        try
        {
            await _firstAttempt.Task
                .WaitAsync(_options.StartupBudget, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning(
                "The content agent started with content not ready; activation continues in the background.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? worker;
        Task? watcher;
        CancellationTokenSource? lifetime;

        lock (_healthGate)
        {
            if (!_started)
            {
                return;
            }

            _started = false;
            worker = _worker;
            watcher = _watcher;
            lifetime = _lifetime;
            _worker = null;
            _watcher = null;
            _lifetime = null;
        }

        lifetime?.Cancel();

        foreach (var background in new[] { worker, watcher })
        {
            if (background is null)
            {
                continue;
            }

            try
            {
                await background.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The caller's shutdown budget expired; the tasks observe the cancelled lifetime.
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogError(
                    "The content agent background task faulted with {ExceptionType}.",
                    exception.GetType().Name);
            }
        }

        lifetime?.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                LiveContentDescriptor descriptor;
                try
                {
                    descriptor = await _source.GetLiveAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    RecordFailure(ContentAgentFailureCode.SourceUnavailable, exception.GetType().Name);
                    _firstAttempt.TrySetResult();
                    await DelayAsync(NextBackoff(), token).ConfigureAwait(false);
                    continue;
                }

                if (descriptor.IsEmpty)
                {
                    // Nothing is live yet. Stay not-ready and keep polling; the host must not crash
                    // because a publisher has not promoted a revision.
                    _firstAttempt.TrySetResult();
                    await WaitForChangeAsync(_options.PollInterval, token).ConfigureAwait(false);
                    continue;
                }

                if (descriptor.Revision == AppliedRevision)
                {
                    // The live revision is already published. A repeated promotion is a no-op.
                    _firstAttempt.TrySetResult();
                    await WaitForChangeAsync(_options.PollInterval, token).ConfigureAwait(false);
                    continue;
                }

                var activated = await TryActivateAsync(descriptor, token).ConfigureAwait(false);

                // Readiness (or the reason it could not be published) is visible before startup returns.
                _firstAttempt.TrySetResult();

                if (activated)
                {
                    _consecutiveFailures = 0;
                    await WaitForChangeAsync(_options.PollInterval, token).ConfigureAwait(false);
                }
                else
                {
                    await DelayAsync(NextBackoff(), token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Requested stop.
        }
        finally
        {
            _firstAttempt.TrySetResult();
        }
    }

    private async Task WatchAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await foreach (var change in _source.WatchAsync(AppliedRevision, token).ConfigureAwait(false))
                {
                    if (!change.AffectsLive || change.Revision.IsEmpty)
                    {
                        _metrics?.IgnoredChange();
                        continue;
                    }

                    SignalChange();
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A dropped watch stream is not an activation failure: the poll loop still converges.
                _logger.LogWarning(
                    "The content revision watch stream ended with {ExceptionType}; the agent will re-open it.",
                    exception.GetType().Name);
            }

            try
            {
                await Task.Delay(_options.WatchRetry, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task<bool> TryActivateAsync(LiveContentDescriptor descriptor, CancellationToken token)
    {
        try
        {
            if (descriptor.BundleHash == ContentHash.Empty)
            {
                // Never verify against an empty expectation: a live revision without a recorded digest is
                // a service failure, not a bundle the agent may accept.
                RecordFailure(
                    ContentAgentFailureCode.SourceUnavailable,
                    FormattableString.Invariant(
                        $"The live revision '{descriptor.Revision.Value:D}' has no verifiable bundle digest."));
                return false;
            }

            var bytes = await _source.DownloadBundleAsync(descriptor, token).ConfigureAwait(false);
            if (ContentHash.From(bytes.Span) != descriptor.BundleHash)
            {
                RecordFailure(
                    ContentAgentFailureCode.HashMismatch,
                    FormattableString.Invariant(
                        $"The downloaded bundle for revision '{descriptor.Revision.Value:D}' does not match its recorded digest."));
                return false;
            }

            var decoded = _decoder.Decode(bytes, _schemaHash, descriptor.Revision);
            if (!decoded.Success || decoded.Snapshot is null)
            {
                RecordFailure(
                    ContentAgentFailureCode.DecodeFailed,
                    FormattableString.Invariant(
                        $"The bundle for revision '{descriptor.Revision.Value:D}' cannot be decoded: {decoded.ErrorCode}."));
                return false;
            }

            if (decoded.Snapshot.Revision != descriptor.Revision)
            {
                RecordFailure(
                    ContentAgentFailureCode.DecodeFailed,
                    FormattableString.Invariant(
                        $"The decoded bundle declares revision '{decoded.Snapshot.Revision.Value:D}' instead of '{descriptor.Revision.Value:D}'."));
                return false;
            }

            if (decoded.Snapshot.SchemaVersion != _options.SchemaVersion ||
                ContentSchemaIdentity.Compute(decoded.Snapshot.SchemaVersion) != _schemaHash)
            {
                RecordFailure(
                    ContentAgentFailureCode.SchemaMismatch,
                    FormattableString.Invariant(
                        $"The snapshot for revision '{descriptor.Revision.Value:D}' declares schema version {decoded.Snapshot.SchemaVersion.Value} instead of {_options.SchemaVersion.Value}."));
                return false;
            }

            var report = ContentValidator.Validate(decoded.Snapshot);
            if (report.HasErrors)
            {
                var codes = FirstErrorCodes(report, 3);
                var detail = FormattableString.Invariant(
                    $"The snapshot for revision '{descriptor.Revision.Value:D}' has {report.ErrorCount} validation error(s): {codes}.");
                RecordFailure(ContentAgentFailureCode.ValidationFailed, detail);
                _logger.LogWarning(
                    "The snapshot for revision {ContentRevision} failed content validation with {ValidationCodes} ({ErrorCount} error(s)).",
                    descriptor.Revision.Value,
                    codes,
                    report.ErrorCount);
                return false;
            }

            // The single atomic step: readers see the previous snapshot or this one, never a merge.
            _readiness.Publish(decoded.Snapshot);
            RecordActivation(descriptor.Revision);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            RecordFailure(ContentAgentFailureCode.Unexpected, exception.GetType().Name);
            return false;
        }
    }

    /// <summary>Reads the revision the agent last published, without racing the worker's write.</summary>
    /// <remarks>
    /// <see cref="ContentRevision"/> is a sixteen-byte struct, so a torn read is possible without a lock.
    /// The watch loop and the poll loop both read it; the worker is the only writer.
    /// </remarks>
    private ContentRevision AppliedRevision
    {
        get
        {
            lock (_healthGate)
            {
                return _applied;
            }
        }
    }

    private void RecordActivation(ContentRevision revision)
    {
        lock (_healthGate)
        {
            _applied = revision;
            _health = new ContentAgentHealth(
                revision,
                true,
                false,
                _health.ActivationCount + 1,
                _health.FailureCount,
                null);
        }

        _metrics?.Activated();
        _logger.LogInformation("Activated content revision {ContentRevision}.", revision.Value);
    }

    private void RecordFailure(ContentAgentFailureCode code, string detail)
    {
        // Record the metric before the health latch is published: a waiter that observes IsDegraded must
        // never read a failure the metric counter has not counted yet (W7-G flake, pinned by W7-H).
        _metrics?.Failed(code);

        lock (_healthGate)
        {
            // Publish the metric before the health snapshot: readers observe Health through a
            // volatile read without taking this gate, so the metric must be visible first.
            _metrics?.Failed(code);

            _health = _health with
            {
                LiveRevision = _readiness.ContentRevision,
                IsReady = _readiness.IsContentReady,
                IsDegraded = true,
                FailureCount = _health.FailureCount + 1,
                LastFailure = new ContentAgentFailure(code, detail),
            };
        }

        // Only the code is logged: the detail may carry a server-side message and the endpoint and token
        // are never logged at all.
        _logger.LogWarning(
            "Content activation failed with {ContentFailureCode}; the live revision is unchanged.",
            code);
    }

    private static string FirstErrorCodes(ValidationReport report, int limit)
    {
        var codes = new List<string>(limit);
        foreach (var diagnostic in report.Diagnostics)
        {
            if (diagnostic.Severity != DiagnosticSeverity.Error)
            {
                continue;
            }

            codes.Add(diagnostic.Code);
            if (codes.Count == limit)
            {
                break;
            }
        }

        return codes.Count == 0 ? "none" : string.Join(", ", codes);
    }

    private TimeSpan NextBackoff()
    {
        _consecutiveFailures = Math.Min(_consecutiveFailures + 1, 16);
        var scaled = _options.InitialBackoff.TotalMilliseconds * Math.Pow(2, _consecutiveFailures - 1);
        return TimeSpan.FromMilliseconds(
            Math.Min(_options.MaxBackoff.TotalMilliseconds, Math.Max(1, scaled)));
    }

    private async Task DelayAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Requested stop.
        }
    }

    /// <summary>Wakes the activation loop at most once per pending change.</summary>
    private void SignalChange()
    {
        try
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // Another live-affecting event already woke the worker; the loop re-reads the live revision.
        }
    }

    /// <summary>Waits for a live-affecting change or the poll interval, whichever comes first.</summary>
    /// <param name="timeout">The maximum wait.</param>
    /// <param name="token">Cancels the wait.</param>
    /// <remarks>
    /// The loop re-reads the authoritative live revision after every wake, so a saturated signal is a
    /// hint, never the source of truth.
    /// </remarks>
    private async Task WaitForChangeAsync(TimeSpan timeout, CancellationToken token)
    {
        try
        {
            await _wake.WaitAsync(timeout, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Requested stop.
        }
    }

    private bool ValidateConfiguration()
    {
        if (string.IsNullOrWhiteSpace(_options.Endpoint))
        {
            // No content service is configured: the agent is disabled and content stays not-ready.
            return false;
        }

        if (string.IsNullOrWhiteSpace(_options.Token))
        {
            // Fail fast and never echo the endpoint: a configured endpoint with no credential is a
            // deployment error, not a transient one.
            throw new InvalidOperationException(
                "The content service endpoint is configured but no bearer token is available.");
        }

        if (!Uri.TryCreate(_options.Endpoint, UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "The content service endpoint must be an absolute HTTP or HTTPS URI.");
        }

        if (_options.SchemaVersion.Value <= 0)
        {
            throw new InvalidOperationException("The content schema version must be positive.");
        }

        if (_options.PollIntervalMilliseconds <= 0 ||
            _options.InitialBackoffMilliseconds <= 0 ||
            _options.MaxBackoffMilliseconds <= 0 ||
            _options.WatchRetryMilliseconds <= 0 ||
            _options.StartupBudgetMilliseconds <= 0)
        {
            throw new InvalidOperationException("The content agent intervals must be positive.");
        }

        if (_options.MaxBackoffMilliseconds < _options.InitialBackoffMilliseconds)
        {
            throw new InvalidOperationException(
                "The content agent maximum backoff must not be smaller than the initial backoff.");
        }

        return true;
    }
}
