namespace CryBits.Server.Auth;

/// <summary>Counts attempts per key in a fixed window, in memory.</summary>
public sealed class AttemptLimiter
{
    private const int MaxKeys = 4096;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (DateTimeOffset Start, int Count)> _windows = [];
    private readonly TimeProvider _time;
    private readonly int _limit;
    private readonly TimeSpan _window;

    /// <summary>Creates a limiter.</summary>
    /// <param name="limit">How many attempts one key may record in a window.</param>
    /// <param name="window">The window length.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    public AttemptLimiter(int limit, TimeSpan window, TimeProvider? timeProvider = null)
    {
        _limit = limit;
        _window = window;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Whether the key has spent its attempts.</summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="true"/> while the key is locked out.</returns>
    public bool IsExhausted(string key)
    {
        lock (_gate)
        {
            return Current(key).Count >= _limit;
        }
    }

    /// <summary>Records one attempt.</summary>
    /// <param name="key">The key.</param>
    public void Record(string key)
    {
        lock (_gate)
        {
            var (start, count) = Current(key);
            if (_windows.Count >= MaxKeys && !_windows.ContainsKey(key))
            {
                // A flood of distinct keys must not grow memory without bound.
                _windows.Clear();
            }

            _windows[key] = (start, count + 1);
        }
    }

    private (DateTimeOffset Start, int Count) Current(string key)
    {
        var now = _time.GetUtcNow();
        return _windows.TryGetValue(key, out var window) && now - window.Start < _window ? window : (now, 0);
    }
}
