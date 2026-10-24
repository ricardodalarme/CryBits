using CryBits.Content.Assets;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Globalization;

namespace CryBits.Audio;

/// <summary>
/// The backend-agnostic audio facade: content activation, asset identity, playback, and diagnostics.
/// </summary>
/// <remarks>
/// <para>
/// The engine owns the mapping from content asset to backend handle. A host activates a content
/// revision once, then plays by <see cref="AssetId"/>; it never holds a backend handle and never needs
/// to know which device resource backs a sound.
/// </para>
/// <para>
/// Activation is split into two phases because device handles are owner-thread resources. Reading the
/// encoded bytes of a revision is I/O and may happen on a worker
/// (<see cref="PrepareContentAsync(ContentRevision, AssetCatalog, IAudioAssetSource)"/>); creating and freeing handles is device work and must happen on
/// the thread that constructed the engine (<see cref="ApplyContent(AudioContentPlan)"/>). <see cref="LoadContent(ContentRevision, AssetCatalog, IAudioAssetSource)"/> is
/// the synchronous one-call form for a host that is already on that thread. Every other member is also
/// owner-thread only and throws <see cref="InvalidOperationException"/> otherwise; that is a
/// programming error, not a gameplay failure.
/// </para>
/// <para>
/// Activation is a revision switch, not a reload: an asset whose identity and content hash survived the
/// switch keeps its handle, so music that is already playing is not interrupted and a looping ambience
/// does not restart. Removed or changed assets are unloaded, which stops their voices before the device
/// resource is freed.
/// </para>
/// <para>
/// Gameplay failures are silent and diagnosed, never thrown: a play of an asset the active revision
/// does not contain returns <see langword="false"/> and reports once per activation, an unreadable
/// payload is skipped, and a disposed engine ignores playback. A cancelled apply unloads every handle it
/// created, so a cancellation cannot leak a device resource.
/// </para>
/// </remarks>
public sealed class AudioEngine : IDisposable
{
    private readonly IAudioBackend _backend;
    private readonly IAudioDiagnostics _diagnostics;
    private readonly Dictionary<AssetId, LoadedAsset> _assets = [];
    private readonly HashSet<AssetId> _reportedMissing = [];
    private readonly SemaphoreSlim _activation = new(1, 1);
    private readonly object _sync = new();
    private readonly int _ownerThreadId;

    private ContentRevision _revision = ContentRevision.Empty;
    private float _masterVolume = 1f;
    private bool _disposed;

    /// <summary>Creates an engine over a backend.</summary>
    /// <param name="backend">The device backend that owns handles and channels.</param>
    /// <param name="diagnostics">The diagnostic sink, or <see langword="null"/> to discard diagnostics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="backend"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The constructing thread becomes the owner thread. Every backend call and every activation apply
    /// must happen on it.
    /// </remarks>
    public AudioEngine(IAudioBackend backend, IAudioDiagnostics? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(backend);

        _backend = backend;
        _diagnostics = diagnostics ?? NullAudioDiagnostics.Instance;
        _ownerThreadId = Environment.CurrentManagedThreadId;
    }

    /// <summary>The active content revision, or <see cref="ContentRevision.Empty"/> before activation.</summary>
    public ContentRevision Revision
    {
        get
        {
            lock (_sync)
            {
                return _revision;
            }
        }
    }

    /// <summary>The sanitized master volume in 0..1.</summary>
    public float MasterVolume => _masterVolume;

    /// <summary>Returns whether the engine has been disposed.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>The number of loaded sound effects in the active revision.</summary>
    public int LoadedSoundCount
    {
        get
        {
            lock (_sync)
            {
                return CountLoaded(AssetKind.Sound);
            }
        }
    }

    /// <summary>The number of loaded music tracks in the active revision.</summary>
    public int LoadedMusicCount
    {
        get
        {
            lock (_sync)
            {
                return CountLoaded(AssetKind.Music);
            }
        }
    }

    /// <summary>Activates a content revision synchronously on the owner thread.</summary>
    /// <param name="revision">The revision being activated; must not be empty.</param>
    /// <param name="catalog">The asset catalog of that revision.</param>
    /// <param name="source">The revision-scoped bytes source.</param>
    /// <returns>What the activation loaded, reused, unloaded, and skipped.</returns>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public AudioContentLoadResult LoadContent(
        ContentRevision revision,
        AssetCatalog catalog,
        IAudioAssetSource source) =>
        LoadContent(revision, catalog, source, CancellationToken.None);

    /// <summary>Activates a content revision synchronously on the owner thread.</summary>
    /// <param name="revision">The revision being activated; must not be empty.</param>
    /// <param name="catalog">The asset catalog of that revision.</param>
    /// <param name="source">The revision-scoped bytes source.</param>
    /// <param name="cancellationToken">Cancels the activation before the bank is swapped.</param>
    /// <returns>What the activation loaded, reused, unloaded, and skipped.</returns>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    /// <exception cref="OperationCanceledException">The activation was cancelled.</exception>
    /// <remarks>
    /// This reads the bytes and loads the handles in one call, so a host that must not stall the frame
    /// uses <see cref="PrepareContentAsync(ContentRevision, AssetCatalog, IAudioAssetSource)"/> and <see cref="ApplyContent(AudioContentPlan)"/> instead.
    /// </remarks>
    public AudioContentLoadResult LoadContent(
        ContentRevision revision,
        AssetCatalog catalog,
        IAudioAssetSource source,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(source);
        EnsureOwnerThread();

        AudioContentPlan plan = Prepare(revision, catalog, source, cancellationToken);
        return ApplyContent(plan, cancellationToken);
    }

    /// <summary>Reads the bytes of a revision on the thread pool without touching the backend.</summary>
    /// <param name="revision">The revision being prepared; must not be empty.</param>
    /// <param name="catalog">The asset catalog of that revision.</param>
    /// <param name="source">The revision-scoped bytes source.</param>
    /// <returns>The plan to apply on the owner thread.</returns>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    public Task<AudioContentPlan> PrepareContentAsync(
        ContentRevision revision,
        AssetCatalog catalog,
        IAudioAssetSource source) =>
        PrepareContentAsync(revision, catalog, source, CancellationToken.None);

    /// <summary>Reads the bytes of a revision on the thread pool without touching the backend.</summary>
    /// <param name="revision">The revision being prepared; must not be empty.</param>
    /// <param name="catalog">The asset catalog of that revision.</param>
    /// <param name="source">The revision-scoped bytes source.</param>
    /// <param name="cancellationToken">Cancels the read between assets.</param>
    /// <returns>The plan to apply on the owner thread.</returns>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    /// <remarks>
    /// No backend handle is created on the worker. The returned plan holds the encoded bytes of every
    /// new or changed audio asset until it is applied; see <see cref="AudioContentPlan"/> for the
    /// memory contract.
    /// </remarks>
    public Task<AudioContentPlan> PrepareContentAsync(
        ContentRevision revision,
        AssetCatalog catalog,
        IAudioAssetSource source,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(_disposed, this);

        return Task.Run(() => Prepare(revision, catalog, source, cancellationToken), cancellationToken);
    }

    /// <summary>Loads a prepared plan into the backend on the owner thread.</summary>
    /// <param name="plan">The plan returned by <see cref="PrepareContentAsync(ContentRevision, AssetCatalog, IAudioAssetSource)"/>.</param>
    /// <returns>What the activation loaded, reused, unloaded, and skipped.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="plan"/> belongs to a different engine.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public AudioContentLoadResult ApplyContent(AudioContentPlan plan) =>
        ApplyContent(plan, CancellationToken.None);

    /// <summary>Loads a prepared plan into the backend on the owner thread.</summary>
    /// <param name="plan">The plan returned by <see cref="PrepareContentAsync(ContentRevision, AssetCatalog, IAudioAssetSource)"/>.</param>
    /// <param name="cancellationToken">
    /// Cancels between assets. Every handle created before the cancellation is unloaded before the
    /// exception leaves this method.
    /// </param>
    /// <returns>What the activation loaded, reused, unloaded, and skipped.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="plan"/> belongs to a different engine.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    /// <exception cref="OperationCanceledException">The apply was cancelled; created handles were freed.</exception>
    public AudioContentLoadResult ApplyContent(
        AudioContentPlan plan,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EnsureOwnerThread();

        if (!ReferenceEquals(plan.Owner, this))
        {
            throw new ArgumentException("The plan belongs to a different audio engine.", nameof(plan));
        }

        _activation.Wait();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            lock (_sync)
            {
                if (plan.BaseRevision != _revision && plan.Revision != _revision)
                {
                    throw new InvalidOperationException(
                        "The plan was prepared from a revision that is no longer active; prepare the current revision again.");
                }
            }

            return Apply(plan, cancellationToken);
        }
        finally
        {
            _activation.Release();
        }
    }

    /// <summary>Plays one sound effect of the active revision.</summary>
    /// <param name="asset">The sound asset identity.</param>
    /// <param name="options">The playback options, or <see langword="null"/> for the defaults.</param>
    /// <returns><see langword="true"/> when the backend was asked to play it.</returns>
    /// <remarks>
    /// An asset the active revision does not contain, or one whose decode failed, is silent and reports
    /// once per activation. Calling this after <see cref="Dispose"/> returns <see langword="false"/>.
    /// A backend device failure is swallowed by the backend so the frame survives.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public bool PlaySound(AssetId asset, AudioPlaybackOptions? options = null)
    {
        if (_disposed)
        {
            return false;
        }

        EnsureOwnerThread();

        if (!TryGetSound(asset, out SoundHandle handle))
        {
            ReportMissing(asset, AudioDiagnosticCodes.UnloadedSound, "sound effect");
            return false;
        }

        _backend.Play(handle, options ?? AudioPlaybackOptions.Default);
        return true;
    }

    /// <summary>Starts or replaces the music of the active revision.</summary>
    /// <param name="asset">The music asset identity.</param>
    /// <param name="volume">The track volume; clamped to 0..1.</param>
    /// <param name="loop">Whether the track repeats.</param>
    /// <returns><see langword="true"/> when the backend was asked to play it.</returns>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public bool PlayMusic(AssetId asset, float volume = 1f, bool loop = true)
    {
        if (_disposed)
        {
            return false;
        }

        EnsureOwnerThread();

        if (!TryGetMusic(asset, out MusicHandle handle))
        {
            ReportMissing(asset, AudioDiagnosticCodes.UnloadedMusic, "music track");
            return false;
        }

        _backend.PlayMusic(handle, new AudioPlaybackOptions(volume: volume).Volume, loop);
        return true;
    }

    /// <summary>Stops the current music track.</summary>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public void StopMusic()
    {
        if (!_disposed)
        {
            EnsureOwnerThread();
            _backend.StopMusic();
        }
    }

    /// <summary>Stops every sound and the music track.</summary>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public void StopAll()
    {
        if (!_disposed)
        {
            EnsureOwnerThread();
            _backend.StopAll();
        }
    }

    /// <summary>Sets the master volume applied to sounds and music.</summary>
    /// <param name="volume">The volume; clamped to 0..1, and a non-finite value becomes zero.</param>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public void SetMasterVolume(float volume)
    {
        EnsureOwnerThread();
        _masterVolume = new AudioPlaybackOptions(volume: volume).Volume;

        if (!_disposed)
        {
            _backend.SetMasterVolume(_masterVolume);
        }
    }

    /// <summary>Advances the backend once per frame, pruning finished one-shots.</summary>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public void Update()
    {
        if (!_disposed)
        {
            EnsureOwnerThread();
            _backend.Update();
        }
    }

    /// <summary>Unloads every asset and disposes the backend on the owner thread.</summary>
    /// <remarks>
    /// Disposal is idempotent. A prepared plan that was never applied holds no handle, so dropping it
    /// leaks nothing.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The caller is not the owner thread.</exception>
    public void Dispose()
    {
        EnsureOwnerThread();

        _activation.Wait();
        try
        {
            if (_disposed)
            {
                return;
            }

            LoadedAsset[] loaded;
            lock (_sync)
            {
                loaded = [.. _assets.Values];
                _assets.Clear();
                _reportedMissing.Clear();
            }

            foreach (LoadedAsset asset in loaded)
            {
                Unload(asset);
            }

            _disposed = true;
            _backend.Dispose();
        }
        finally
        {
            _activation.Release();
        }
    }

    private AudioContentPlan Prepare(
        ContentRevision revision,
        AssetCatalog catalog,
        IAudioAssetSource source,
        CancellationToken cancellationToken)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A content activation needs a real revision.", nameof(revision));
        }

        Dictionary<AssetId, LoadedAsset> current;
        lock (_sync)
        {
            current = new Dictionary<AssetId, LoadedAsset>(_assets);
        }

        ContentRevision baseRevision;
        lock (_sync)
        {
            baseRevision = _revision;
        }

        var assets = ImmutableArray.CreateBuilder<PlannedAudioAsset>();
        var misses = ImmutableArray.CreateBuilder<AudioPrepareMiss>();
        var present = ImmutableHashSet.CreateBuilder<AssetId>();
        long byteCount = 0;
        var reused = 0;

        foreach (AssetDescriptor descriptor in catalog.All)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (descriptor.Kind is not (AssetKind.Sound or AssetKind.Music))
            {
                continue;
            }

            present.Add(descriptor.Id);

            if (current.TryGetValue(descriptor.Id, out LoadedAsset existing)
                && existing.Kind == descriptor.Kind
                && existing.Hash == descriptor.ContentHash)
            {
                reused++;
                continue;
            }

            ReadOnlyMemory<byte> bytes;
            try
            {
                if (!source.TryGet(descriptor.Id, out bytes))
                {
                    misses.Add(new AudioPrepareMiss(
                        AudioDiagnosticCodes.MissingAsset,
                        descriptor.Id,
                        "Asset bytes are absent from the active revision."));
                    continue;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                misses.Add(new AudioPrepareMiss(
                    AudioDiagnosticCodes.UnreadableAsset,
                    descriptor.Id,
                    exception.Message));
                continue;
            }

            if (bytes.IsEmpty)
            {
                misses.Add(new AudioPrepareMiss(
                    AudioDiagnosticCodes.UnreadableAsset,
                    descriptor.Id,
                    "Asset bytes are empty."));
                continue;
            }

            byte[] copy = bytes.ToArray();
            assets.Add(new PlannedAudioAsset(descriptor.Id, descriptor.Kind, descriptor.ContentHash, copy));
            byteCount += copy.Length;
        }

        return new AudioContentPlan(
            this,
            revision,
            baseRevision,
            assets.ToImmutable(),
            misses.ToImmutable(),
            present.ToImmutable(),
            reused,
            byteCount);
    }

    private AudioContentLoadResult Apply(AudioContentPlan plan, CancellationToken cancellationToken)
    {
        Dictionary<AssetId, LoadedAsset> current;
        lock (_sync)
        {
            current = new Dictionary<AssetId, LoadedAsset>(_assets);
        }

        foreach (AudioPrepareMiss miss in plan.Misses)
        {
            Report(miss.Code, miss.Message, miss.Id);
        }

        var next = new Dictionary<AssetId, LoadedAsset>();
        foreach (KeyValuePair<AssetId, LoadedAsset> pair in current)
        {
            if (plan.PresentAssets.Contains(pair.Key))
            {
                next.Add(pair.Key, pair.Value);
            }
        }

        var created = new List<LoadedAsset>();
        var loaded = 0;
        var reused = plan.ReusedCount;
        var missing = plan.Misses.Length;

        try
        {
            foreach (PlannedAudioAsset planned in plan.Assets)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (current.TryGetValue(planned.Id, out LoadedAsset existing)
                    && existing.Kind == planned.Kind
                    && existing.Hash == planned.Hash)
                {
                    next[planned.Id] = existing;
                    reused++;
                    continue;
                }

                // A changed asset that fails to load must not silently keep the old bytes.
                next.Remove(planned.Id);

                try
                {
                    LoadedAsset asset = planned.Kind == AssetKind.Sound
                        ? new LoadedAsset(
                            AssetKind.Sound,
                            planned.Hash,
                            RequireSound(planned),
                            MusicHandle.None)
                        : new LoadedAsset(
                            AssetKind.Music,
                            planned.Hash,
                            SoundHandle.None,
                            RequireMusic(planned));

                    next[planned.Id] = asset;
                    created.Add(asset);
                    loaded++;
                }
                catch (Exception exception)
                {
                    missing++;
                    Report(AudioDiagnosticCodes.UndecodableAsset, exception.Message, planned.Id);
                }
            }
        }
        catch
        {
            UnloadCreated(created);
            throw;
        }

        var unload = new List<LoadedAsset>();
        foreach (KeyValuePair<AssetId, LoadedAsset> pair in current)
        {
            if (!next.TryGetValue(pair.Key, out LoadedAsset replacement)
                || replacement.Kind != pair.Value.Kind
                || replacement.Sound != pair.Value.Sound
                || replacement.Music != pair.Value.Music)
            {
                unload.Add(pair.Value);
            }
        }

        lock (_sync)
        {
            _assets.Clear();
            foreach (KeyValuePair<AssetId, LoadedAsset> pair in next)
            {
                _assets.Add(pair.Key, pair.Value);
            }

            _revision = plan.Revision;
            _reportedMissing.Clear();
        }

        foreach (LoadedAsset asset in unload)
        {
            Unload(asset);
        }

        return new AudioContentLoadResult(plan.Revision, loaded, reused, unload.Count, missing);
    }

    private SoundHandle RequireSound(PlannedAudioAsset planned)
    {
        SoundHandle handle = _backend.LoadSound(planned.Id, planned.Bytes);
        if (handle.IsNone)
        {
            throw new InvalidOperationException("The backend refused the sound.");
        }

        return handle;
    }

    private MusicHandle RequireMusic(PlannedAudioAsset planned)
    {
        MusicHandle handle = _backend.LoadMusic(planned.Id, planned.Bytes);
        if (handle.IsNone)
        {
            throw new InvalidOperationException("The backend refused the music track.");
        }

        return handle;
    }

    private void UnloadCreated(List<LoadedAsset> created)
    {
        foreach (LoadedAsset asset in created)
        {
            Unload(asset);
        }
    }

    private bool TryGetSound(AssetId asset, out SoundHandle handle)
    {
        lock (_sync)
        {
            if (_assets.TryGetValue(asset, out LoadedAsset loaded)
                && loaded.Kind == AssetKind.Sound
                && !loaded.Sound.IsNone)
            {
                handle = loaded.Sound;
                return true;
            }
        }

        handle = SoundHandle.None;
        return false;
    }

    private bool TryGetMusic(AssetId asset, out MusicHandle handle)
    {
        lock (_sync)
        {
            if (_assets.TryGetValue(asset, out LoadedAsset loaded)
                && loaded.Kind == AssetKind.Music
                && !loaded.Music.IsNone)
            {
                handle = loaded.Music;
                return true;
            }
        }

        handle = MusicHandle.None;
        return false;
    }

    private int CountLoaded(AssetKind kind)
    {
        var count = 0;
        foreach (LoadedAsset loaded in _assets.Values)
        {
            if (loaded.Kind == kind)
            {
                count++;
            }
        }

        return count;
    }

    private void Unload(in LoadedAsset asset)
    {
        if (!asset.Sound.IsNone)
        {
            _backend.UnloadSound(asset.Sound);
        }

        if (!asset.Music.IsNone)
        {
            _backend.UnloadMusic(asset.Music);
        }
    }

    private void EnsureOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
        {
            throw new InvalidOperationException(
                "Audio playback, activation apply, and disposal must run on the engine's owner thread.");
        }
    }

    private void ReportMissing(AssetId asset, string code, string kind)
    {
        bool report;
        lock (_sync)
        {
            report = _reportedMissing.Add(asset);
        }

        if (report)
        {
            Report(
                code,
                FormattableString.Invariant($"The active revision has no loaded {kind} for this asset."),
                asset);
        }
    }

    private void Report(string code, string message, AssetId asset) =>
        _diagnostics.Report(new Diagnostic(
            code,
            DiagnosticSeverity.Warning,
            message,
            asset.Value.ToString("D", CultureInfo.InvariantCulture)));

    private readonly record struct LoadedAsset(
        AssetKind Kind,
        ContentHash Hash,
        SoundHandle Sound,
        MusicHandle Music);
}
