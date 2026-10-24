using CryBits.Content.Assets;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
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
/// Activation is a revision switch, not a reload: an asset whose identity and content hash survived the
/// switch keeps its handle, so music that is already playing is not interrupted and a looping ambience
/// does not restart. Removed or changed assets are unloaded, which stops their voices before the device
/// resource is freed.
/// </para>
/// <para>
/// Every failure that can happen while the game runs is silent and diagnosed, never thrown: a play of
/// an asset the active revision does not contain returns <see langword="false"/> and reports once, an
/// unreadable payload is skipped, and a disposed engine ignores playback. The only throwing paths are
/// programming errors such as a null catalog or an empty revision.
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

    private ContentRevision _revision = ContentRevision.Empty;
    private float _masterVolume = 1f;
    private bool _disposed;

    /// <summary>Creates an engine over a backend.</summary>
    /// <param name="backend">The device backend that owns handles and channels.</param>
    /// <param name="diagnostics">The diagnostic sink, or <see langword="null"/> to discard diagnostics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="backend"/> is <see langword="null"/>.</exception>
    public AudioEngine(IAudioBackend backend, IAudioDiagnostics? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(backend);

        _backend = backend;
        _diagnostics = diagnostics ?? NullAudioDiagnostics.Instance;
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

    /// <summary>Activates a content revision, loading its audio and unloading what it removed.</summary>
    /// <param name="revision">The revision being activated; must not be empty.</param>
    /// <param name="catalog">The asset catalog of that revision.</param>
    /// <param name="source">The revision-scoped bytes source.</param>
    /// <returns>What the activation loaded, reused, unloaded, and skipped.</returns>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <remarks>
    /// The call blocks while the new assets decode. A host that must not stall its frame uses
    /// <see cref="LoadContentAsync"/> instead; both produce the same end state.
    /// </remarks>
    public AudioContentLoadResult LoadContent(
        ContentRevision revision,
        AssetCatalog catalog,
        IAudioAssetSource source)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(source);

        _activation.Wait();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return Activate(revision, catalog, source, CancellationToken.None);
        }
        finally
        {
            _activation.Release();
        }
    }

    /// <summary>
    /// Activates a content revision, decoding the new assets on the thread pool.
    /// </summary>
    /// <param name="revision">The revision being activated; must not be empty.</param>
    /// <param name="catalog">The asset catalog of that revision.</param>
    /// <param name="source">The revision-scoped bytes source.</param>
    /// <param name="cancellationToken">Cancels the activation before it is applied.</param>
    /// <returns>What the activation loaded, reused, unloaded, and skipped.</returns>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    /// <exception cref="OperationCanceledException">The activation was cancelled.</exception>
    /// <remarks>
    /// Decoding and handle creation happen off the caller's thread. The engine applies the finished
    /// bank atomically, so a half-loaded revision is never observable. Activations are serialized: a
    /// second call waits for the first instead of racing it.
    /// </remarks>
    public async Task<AudioContentLoadResult> LoadContentAsync(
        ContentRevision revision,
        AssetCatalog catalog,
        IAudioAssetSource source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(source);

        await _activation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return await Task.Run(
                () => Activate(revision, catalog, source, cancellationToken),
                cancellationToken).ConfigureAwait(false);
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
    /// </remarks>
    public bool PlaySound(AssetId asset, AudioPlaybackOptions? options = null)
    {
        if (_disposed)
        {
            return false;
        }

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
    public bool PlayMusic(AssetId asset, float volume = 1f, bool loop = true)
    {
        if (_disposed)
        {
            return false;
        }

        if (!TryGetMusic(asset, out MusicHandle handle))
        {
            ReportMissing(asset, AudioDiagnosticCodes.UnloadedMusic, "music track");
            return false;
        }

        _backend.PlayMusic(handle, new AudioPlaybackOptions(volume: volume).Volume, loop);
        return true;
    }

    /// <summary>Stops the current music track.</summary>
    public void StopMusic()
    {
        if (!_disposed)
        {
            _backend.StopMusic();
        }
    }

    /// <summary>Stops every sound and the music track.</summary>
    public void StopAll()
    {
        if (!_disposed)
        {
            _backend.StopAll();
        }
    }

    /// <summary>Sets the master volume applied to sounds and music.</summary>
    /// <param name="volume">The volume; clamped to 0..1, and a non-finite value becomes zero.</param>
    public void SetMasterVolume(float volume)
    {
        _masterVolume = new AudioPlaybackOptions(volume: volume).Volume;

        if (!_disposed)
        {
            _backend.SetMasterVolume(_masterVolume);
        }
    }

    /// <summary>Advances the backend once per frame, pruning finished one-shots.</summary>
    public void Update()
    {
        if (!_disposed)
        {
            _backend.Update();
        }
    }

    /// <summary>Unloads every asset and disposes the backend.</summary>
    /// <remarks>
    /// A content activation already in flight finishes before disposal proceeds; the handles it created
    /// are then unloaded with the rest. Disposal is idempotent.
    /// </remarks>
    public void Dispose()
    {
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

    private AudioContentLoadResult Activate(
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

        var next = new Dictionary<AssetId, LoadedAsset>();
        var loaded = 0;
        var reused = 0;
        var missing = 0;

        foreach (AssetDescriptor descriptor in catalog.All)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (descriptor.Kind is not (AssetKind.Sound or AssetKind.Music))
            {
                continue;
            }

            if (current.TryGetValue(descriptor.Id, out LoadedAsset existing)
                && existing.Kind == descriptor.Kind
                && existing.Hash == descriptor.ContentHash)
            {
                next.Add(descriptor.Id, existing);
                reused++;
                continue;
            }

            if (!source.TryGet(descriptor.Id, out ReadOnlyMemory<byte> bytes))
            {
                missing++;
                Report(AudioDiagnosticCodes.MissingAsset, "Asset bytes are absent from the active revision.", descriptor.Id);
                continue;
            }

            if (bytes.IsEmpty)
            {
                missing++;
                Report(AudioDiagnosticCodes.UnreadableAsset, "Asset bytes are empty.", descriptor.Id);
                continue;
            }

            try
            {
                if (descriptor.Kind == AssetKind.Sound)
                {
                    SoundHandle handle = _backend.LoadSound(descriptor.Id, bytes.Span);
                    if (handle.IsNone)
                    {
                        missing++;
                        Report(AudioDiagnosticCodes.UndecodableAsset, "The backend refused the sound.", descriptor.Id);
                        continue;
                    }

                    next.Add(descriptor.Id, new LoadedAsset(descriptor.Kind, descriptor.ContentHash, handle, MusicHandle.None));
                }
                else
                {
                    MusicHandle handle = _backend.LoadMusic(descriptor.Id, bytes.Span);
                    if (handle.IsNone)
                    {
                        missing++;
                        Report(AudioDiagnosticCodes.UndecodableAsset, "The backend refused the music track.", descriptor.Id);
                        continue;
                    }

                    next.Add(descriptor.Id, new LoadedAsset(descriptor.Kind, descriptor.ContentHash, SoundHandle.None, handle));
                }

                loaded++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                missing++;
                Report(AudioDiagnosticCodes.UndecodableAsset, exception.Message, descriptor.Id);
            }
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

            _revision = revision;
            _reportedMissing.Clear();
        }

        foreach (LoadedAsset asset in unload)
        {
            Unload(asset);
        }

        return new AudioContentLoadResult(revision, loaded, reused, unload.Count, missing);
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
