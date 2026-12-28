using System.Collections.Concurrent;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// Keeps each character in the hands of one session at a time.
/// </summary>
/// <remarks>
/// A claim is taken before a character is loaded or deleted and held until the session has queued its last
/// save. A new claim waits until that save is stored, so it can never read an older copy.
/// </remarks>
public sealed class CharacterClaims
{
    private const int RetryMilliseconds = 20;

    private readonly ConcurrentDictionary<Guid, Claim> _held = [];
    private readonly Func<Guid, bool> _hasPendingSave;
    private readonly Func<Guid, bool> _isLingering;
    private readonly int _retries;

    /// <summary>Creates the registry.</summary>
    /// <param name="hasPendingSave">
    /// Whether a character is still in the world or has a save that is not stored yet, or
    /// <see langword="null"/> when nothing saves characters.
    /// </param>
    /// <param name="saveWait">How long a claim waits for a pending save; five seconds by default.</param>
    /// <param name="isLingering">
    /// Whether a character is still in the world without a session, or <see langword="null"/> when none can be.
    /// </param>
    public CharacterClaims(
        Func<Guid, bool>? hasPendingSave = null,
        TimeSpan? saveWait = null,
        Func<Guid, bool>? isLingering = null
    )
    {
        _isLingering = isLingering ?? (static _ => false);
        _hasPendingSave = hasPendingSave ?? (static _ => false);
        _retries = (int)((saveWait ?? TimeSpan.FromSeconds(5)).TotalMilliseconds / RetryMilliseconds);
    }

    /// <summary>Whether a session or an operation holds a character.</summary>
    /// <param name="characterId">The character.</param>
    public bool IsClaimed(Guid characterId) => _held.ContainsKey(characterId);

    /// <summary>Whether a character is in the world without a session, so it cannot be removed yet.</summary>
    /// <param name="characterId">The character.</param>
    public bool IsLingering(Guid characterId) => _isLingering(characterId);

    /// <summary>Claims a character.</summary>
    /// <param name="characterId">The character.</param>
    /// <param name="cancellationToken">Cancels the wait for a pending save.</param>
    /// <returns>
    /// The claim, released by disposing it, or <see langword="null"/> when another session holds the
    /// character or its last save was not stored in time.
    /// </returns>
    public async Task<IDisposable?> TryClaimAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        var claim = new Claim(this, characterId);
        if (!_held.TryAdd(characterId, claim))
        {
            return null;
        }

        var settled = false;
        try
        {
            for (var attempt = 0; _hasPendingSave(characterId); attempt++)
            {
                if (attempt >= _retries)
                {
                    return null;
                }

                await Task.Delay(RetryMilliseconds, cancellationToken).ConfigureAwait(false);
            }

            settled = true;
            return claim;
        }
        finally
        {
            if (!settled)
            {
                claim.Dispose();
            }
        }
    }

    private sealed class Claim(CharacterClaims owner, Guid characterId) : IDisposable
    {
        // Removing by value keeps a second dispose from releasing a later claim.
        public void Dispose() => owner._held.TryRemove(new KeyValuePair<Guid, Claim>(characterId, this));
    }
}
