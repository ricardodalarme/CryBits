using System.Net;
using System.Net.Sockets;

namespace CryBits.Server.Accounts.Login;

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
    /// <param name="limit">How many attempts one key may take in a window.</param>
    /// <param name="window">The window length.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    public AttemptLimiter(int limit, TimeSpan window, TimeProvider? timeProvider = null)
    {
        _limit = limit;
        _window = window;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Takes one attempt. Checking and counting are one step, so parallel callers cannot overshoot.</summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="false"/> when the key has none left.</returns>
    public bool TryTake(string key)
    {
        lock (_gate)
        {
            var (start, count) = Current(key);
            if (count >= _limit)
            {
                return false;
            }

            if (_windows.Count >= MaxKeys && !_windows.ContainsKey(key))
            {
                Trim();
            }

            _windows[key] = (start, count + 1);
            return true;
        }
    }

    /// <summary>Gives back one attempt that should not count, such as a successful login.</summary>
    /// <param name="key">The key.</param>
    public void Refund(string key)
    {
        lock (_gate)
        {
            var (start, count) = Current(key);
            if (count > 0)
            {
                _windows[key] = (start, count - 1);
            }
        }
    }

    /// <summary>
    /// Groups the addresses one client can pick freely: an IPv6 address counts as its /64, anything else
    /// as itself.
    /// </summary>
    /// <param name="address">The peer address, or <see langword="null"/> when unknown.</param>
    /// <returns>The key to limit by.</returns>
    public static string? AddressKey(string? address)
    {
        if (!IPAddress.TryParse(address, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address;
        }

        if (parsed.IsIPv4MappedToIPv6)
        {
            return parsed.MapToIPv4().ToString();
        }

        var bytes = parsed.GetAddressBytes();
        bytes.AsSpan(8).Clear();
        return new IPAddress(bytes) + "/64";
    }

    // A flood of distinct keys must not grow memory without bound, but it must not reset everyone either:
    // finished windows go first, and only a map still full of live ones is cleared.
    private void Trim()
    {
        var now = _time.GetUtcNow();
        foreach (var (key, window) in _windows)
        {
            if (now - window.Start >= _window)
            {
                _windows.Remove(key);
            }
        }

        if (_windows.Count >= MaxKeys)
        {
            _windows.Clear();
        }
    }

    private (DateTimeOffset Start, int Count) Current(string key)
    {
        var now = _time.GetUtcNow();
        return _windows.TryGetValue(key, out var window) && now - window.Start < _window ? window : (now, 0);
    }
}
