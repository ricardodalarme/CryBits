using CryBits.Audio;
using CryBits.Audio.MonoGame;

namespace CryBits.Client.Composition.Audio;

/// <summary>
/// A thread the client owns for device-bound work.
/// </summary>
/// <remarks>
/// A MonoGame/OpenAL device is owner-thread bound: creating a voice off that thread throws, and disposing
/// one off it can fault. The client host runs its loop and its device work on one dedicated thread, so the
/// audio host asserts ownership before it touches the engine and marshals a cross-thread dispose back.
/// </remarks>
public interface IClientThreadDispatcher
{
    /// <summary>Returns whether the calling thread is the owner.</summary>
    bool IsOwnerThread { get; }

    /// <summary>Invokes an action on the owner thread.</summary>
    /// <param name="action">The action to run.</param>
    /// <returns>A task that completes after the action ran.</returns>
    Task InvokeAsync(Action action);
}

/// <summary>
/// A dispatcher with no affinity, used by headless tests and by a single-threaded host.
/// </summary>
/// <remarks>Every call runs inline and is treated as the owner thread.</remarks>
public sealed class InlineClientThreadDispatcher : IClientThreadDispatcher
{
    /// <summary>The shared instance.</summary>
    public static InlineClientThreadDispatcher Instance { get; } = new();

    /// <inheritdoc />
    public bool IsOwnerThread => true;

    /// <inheritdoc />
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Creates the audio backend.
/// </summary>
/// <remarks>
/// The factory is resolved only when the host starts audio on its owner thread, so resolving the container
/// never opens an audio device.
/// </remarks>
public interface IAudioBackendFactory
{
    /// <summary>Creates one backend.</summary>
    /// <returns>The backend; the caller owns it.</returns>
    IAudioBackend Create();
}

/// <summary>
/// Creates the MonoGame audio backend.
/// </summary>
public sealed class MonoGameAudioBackendFactory : IAudioBackendFactory
{
    private readonly ClientAudioOptions _options;

    /// <summary>Creates the factory.</summary>
    /// <param name="options">The audio options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public MonoGameAudioBackendFactory(ClientAudioOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc />
    public IAudioBackend Create() =>
        new MonoGameAudioBackend(
            new MonoGameAudioOptions
            {
                ChannelCapacity = _options.ChannelCapacity,
                MusicDirectory = _options.MusicDirectory,
            });
}

/// <summary>
/// Owns the audio engine on the client's game thread.
/// </summary>
/// <remarks>
/// <para>
/// The engine is created lazily when the host starts its loop, never when the container resolves the type.
/// Every method that touches the engine asserts or marshals to the owner thread: a Generic Host
/// <c>StopAsync</c> continuation commonly runs on a pool thread, and disposing an OpenAL context there
/// would throw.
/// </para>
/// <para>
/// A client with audio disabled composes this object with no factory and reports <see langword="null"/> for
/// <see cref="Engine"/>; every caller already handles a silent client.
/// </para>
/// </remarks>
public sealed class AudioHost : IAsyncDisposable
{
    private readonly IAudioBackendFactory? _factory;
    private readonly IClientThreadDispatcher _thread;
    private readonly ClientAudioOptions _options;
    private AudioEngine? _engine;
    private bool _disposed;

    /// <summary>Creates the host.</summary>
    /// <param name="factory">The backend factory, or <see langword="null"/> when audio is disabled.</param>
    /// <param name="thread">The owner-thread dispatcher.</param>
    /// <param name="options">The audio options.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public AudioHost(
        IAudioBackendFactory? factory,
        IClientThreadDispatcher thread,
        ClientAudioOptions options)
    {
        _factory = factory;
        _thread = thread ?? throw new ArgumentNullException(nameof(thread));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>The engine, or <see langword="null"/> before start or when audio is disabled.</summary>
    public AudioEngine? Engine => _engine;

    /// <summary>Returns whether an engine exists.</summary>
    public bool IsStarted => _engine is not null;

    /// <summary>Creates the engine on the owner thread.</summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public void Start()
    {
        if (_engine is not null || _disposed)
        {
            return;
        }

        if (_factory is null || !_options.Enabled)
        {
            return;
        }

        if (!_thread.IsOwnerThread)
        {
            throw new InvalidOperationException(
                "AudioEngine must be constructed on the client's game thread.");
        }

        _engine = new AudioEngine(_factory.Create());
        _engine.SetMasterVolume(_options.MasterVolume);
    }

    /// <summary>Applies a prepared content plan on the owner thread.</summary>
    /// <param name="plan">The plan to apply.</param>
    /// <returns>The load result, or <see langword="null"/> when audio is not running.</returns>
    public Task<AudioContentLoadResult?> ApplyContentAsync(AudioContentPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return RunAsync(() => _engine?.ApplyContent(plan));
    }

    /// <summary>Advances the engine once.</summary>
    public void Update()
    {
        if (_engine is null)
        {
            return;
        }

        if (!_thread.IsOwnerThread)
        {
            // The frame ticker already runs on the owner thread; a stray caller is ignored rather than
            // risking a device call from a pool thread.
            return;
        }

        _engine.Update();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_engine is null)
        {
            return;
        }

        if (_thread.IsOwnerThread)
        {
            _engine.Dispose();
            _engine = null;
            return;
        }

        AudioEngine? engine = _engine;
        _engine = null;
        await _thread.InvokeAsync(engine.Dispose).ConfigureAwait(false);
    }

    private async Task<T?> RunAsync<T>(Func<T?> action)
    {
        if (_engine is null)
        {
            return default;
        }

        if (_thread.IsOwnerThread)
        {
            return action();
        }

        T? result = default;
        await _thread.InvokeAsync(() => result = action()).ConfigureAwait(false);
        return result;
    }
}
